// What this file is:
// Native-domain executable Buk tests. `NativeCollectionTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs host programs plus published consumers.
// Why and how:
// Separate collections keep native work parallel without sharing artifact directories. The residual
// payload discharge scenarios live in NativeResidualPayloadTests so they can run as parallel shards.
// Class-level Slice traits select product filters without replacing Category traits.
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

[<Trait("Slice", "native")>]
type NativeCollectionTests() =

    [<Fact; Trait("Category", "Native"); Trait("Category", "Ffi")>]
    member _.``float C bridges retain width signed zero and NaN bits through host ABI``() =
        let source =
            """@link(test) module Main;
export extern unsafe func round_single(value: C.Float): C.Float [noalloc, no_panic, no_trap];
export extern unsafe func round_double(value: C.Double): C.Double [noalloc, no_panic, no_trap];
export extern unsafe func add_single(left: C.Float, right: C.Float): C.Float [noalloc, no_panic, no_trap];
export extern unsafe func add_double(left: C.Double, right: C.Double): C.Double [noalloc, no_panic, no_trap];
export func Main(): i32
{
    let singleZero: f32 = -0.0;
    let doubleZero: f64 = -0.0;
    let singleNan = f32.FromBits(0xffc12345);
    let doubleNan = f64.FromBits(0xfff8123456789abc);
    unsafe "the C fixture uses matching IEEE scalar declarations and returns arguments unchanged" {
        if f32.From(round_single(C.Float.From(singleZero))).ToBits() != singleZero.ToBits() { return 1; }
        if f64.From(round_double(C.Double.From(doubleZero))).ToBits() != doubleZero.ToBits() { return 2; }
        if f32.From(round_single(C.Float.From(singleNan))).ToBits() != singleNan.ToBits() { return 3; }
        if f64.From(round_double(C.Double.From(doubleNan))).ToBits() != doubleNan.ToBits() { return 4; }
        let single: f32 = 1.25;
        if f32.From(add_single(C.Float.From(single), C.Float.From(single))) != 2.5 { return 5; }
        if f64.From(add_double(C.Double.From(1.25), C.Double.From(2.75))) != 4.0 { return 6; }
    }
    return 42;
}"""

        let native =
            """float round_single(float value) { return value; }
double round_double(double value) { return value; }
float add_single(float left, float right) { return left + right; }
double add_double(double left, double right) { return left + right; }
"""

        RuntimeSupport.buildAndRunRuntimeWithNative "float-native-bridges" source native (RuntimeSupport.expectExit 42)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``interpolation evaluates before writes and cleans owners on sink and hole failure without formatting allocation``
        ()
        =
        let source =
            """@link(test) module Main;
import Std.Kernel.{Option};
import Std.Kernel.Text.{TextEquals};
import Std.Kernel.Format.{TextWriter,DisplayFormat};
export extern unsafe func mark_eval(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_display(value: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func mark_write(length: C.Size, first: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func counts_match(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func begin_presentations(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func presentation_counts_match(): i32 [noalloc, no_panic, no_trap];
union E { Alloc(AllocError), Stop }
@move_only struct Item { Data: OwnedArray[u8]; Id: i32; }
conform Item to DisplayFormat
{
    func Display[W](self, change writer: W) fails W.Error requires W: TextWriter
    {
        unsafe "observe display separately from hole evaluation" { mark_display(self.Id); }
        try self.Id.Display(change writer);
    }
}
struct Sink { Writes: usize; }
conform Sink to TextWriter
{
    type Error = E;
    func Write(change self, text: StringView) fails E
    {
        if TextEquals(text, "!") { fail .Stop; }
        let first = match text.GetByteChecked(0) { .None => -1, .Some(value) => i32.From(value), };
        unsafe "observe output and reject writes before every hole was evaluated" { mark_write(C.Size.From(text.ByteLength()), first); }
        self.Writes = self.Writes + 1;
    }
}
func Make(id: i32, in storage: Allocator): Item fails E
{
    let bytes = OwnedArray[u8].Create(1, |index| 0) catch { error => fail E.Alloc(error), };
    unsafe "observe a hole after its backing was allocated" { mark_eval(id); }
    return Item { Data: bytes, Id: id };
}
func FailHole(): i32 fails E
{
    unsafe "observe the later failing hole" { mark_eval(4); }
    fail .Stop;
}
func SinkFailure(in storage: Allocator): i32 fails E
{
    var sink = Sink { Writes: 0 };
    try $"{try Make(1)}!{try Make(2)}".Display(change sink);
    return 0;
}
func HoleFailure(in storage: Allocator): i32 fails E
{
    var sink = Sink { Writes: 0 };
    try $"{try Make(3)}{try FailHole()}".Display(change sink);
    return 0;
}
func Presentations(): i32 fails E
{
    var sink = Sink { Writes: 0 };
    let single: f32 = 1.23456789;
    let unsigned: u64 = 42;
    try $"{1.25}|{single}|{-0.0:.2}|{1234.0:.3g}|{unsigned:x}|{unsigned:b}|{true:>6}|{'é':<3}|{42:^7}".Display(change sink);
    return 0;
}
export func Main(in storage: Allocator): i32
{
    let first = SinkFailure() catch { .Stop => 1, .Alloc(_) => 0, };
    let second = HoleFailure() catch { .Stop => 1, .Alloc(_) => 0, };
    if first != 1 or second != 1 { return 1; }
    unsafe "all temporary owners have left both failure scopes" {
        if counts_match() != 1 { return 2; }
        begin_presentations();
    }
    let result = Presentations() catch { _ => 3, };
    if result != 0 { return 3; }
    unsafe "numeric and padded presentations allocate no backing" {
        if presentation_counts_match() != 1 { return 4; }
    }
    return 42;
}"""

        let native =
            """#if defined(_WIN32)
typedef unsigned long long SIZE_T;
#define ALIGN16 __declspec(align(16))
#else
typedef unsigned long SIZE_T;
#define ALIGN16 __attribute__((aligned(16)))
#endif
ALIGN16 static unsigned char backing[3][128];
static int attempts, allocations, frees, invalid_frees, released[3];
static int evaluations, displays, writes, written, invalid_order, presentations, presentation_attempts;
void mark_eval(int value) { evaluations = evaluations * 10 + value; }
void mark_display(int value) { displays = displays * 10 + value; }
void mark_write(SIZE_T length, int first) {
    if (!presentations && evaluations != 12) invalid_order++;
    writes++;
    if (length) written = first;
}
int counts_match(void) {
    return attempts == 3 && allocations == 3 && frees == 3 && invalid_frees == 0 &&
           evaluations == 1234 && displays == 1 && writes == 2 &&
           written == '1' && invalid_order == 0;
}
void begin_presentations(void) { presentations = 1; writes = 0; presentation_attempts = attempts; }
int presentation_counts_match(void) {
    return attempts == presentation_attempts && allocations == 3 && frees == 3 && invalid_frees == 0 && writes > 0;
}
static void* allocate(SIZE_T bytes) {
    attempts++;
    if (allocations >= 3 || bytes > sizeof(backing[0])) return (void*)0;
    return backing[allocations++];
}
static void release(void* value) {
    if (!value) return;
    for (int i = 0; i < allocations; i++) {
        if (value == backing[i] && !released[i]) { released[i] = 1; frees++; return; }
    }
    invalid_frees++;
}
#if defined(_WIN32)
typedef unsigned long DWORD;
void* GetProcessHeap(void) { return (void*)1; }
void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; return allocate(bytes); }
void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) {
    (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0;
}
int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; release(value); return 1; }
#else
void* malloc(SIZE_T bytes) { return allocate(bytes); }
void* realloc(void* value, SIZE_T bytes) { if (!value) return allocate(bytes); (void)bytes; return (void*)0; }
void free(void* value) { release(value); }
#endif"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            "interpolation-failure-order"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``owned interpolation allocates only named storage and releases it on allocation failure``() =
        let source =
            """@link(test) module Main;
import Std.Memory.Text.{String};
import Std.Kernel.Text.{TextEquals};
export extern unsafe func begin_epoch(failAt: i32): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func check_epoch(attempts: i32, allocated: i32, released: i32): i32 [noalloc, no_panic, no_trap];
func Success(in storage: Allocator): i32 fails AllocError
{
    let text = try String.Format($"{42}");
    if not TextEquals(text.AsView(), "42") { return 1; }
    unsafe "the owned result retains exactly one allocation in its named storage" {
        if check_epoch(2, 1, 0) != 1 { return 2; }
    }
    return 0;
}
func Failure(in storage: Allocator): i32 fails AllocError
{
    let text = try String.Format($"a{42}xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx");
    return i32.Truncate(text.ByteLength());
}
export func Main(in storage: Allocator): i32
{
    unsafe "start a fresh native allocation observation" { begin_epoch(0); }
    let success = Success() catch { _ => 3, };
    if success != 0 { return success; }
    unsafe "the owned result is released after its scope ends" {
        if check_epoch(2, 1, 1) != 1 { return 4; }
        begin_epoch(1);
    }
    let initialFailure = Failure() catch { _ => -1, };
    if initialFailure != -1 { return 5; }
    unsafe "initial allocation failure owns no backing" {
        if check_epoch(1, 0, 0) != 1 { return 6; }
        begin_epoch(3);
    }
    let growthFailure = Failure() catch { _ => -1, };
    if growthFailure != -1 { return 7; }
    unsafe "a later failing write releases the builder's earlier allocation" {
        if check_epoch(3, 1, 1) != 1 { return 8; }
    }
    return 42;
}"""

        let native =
            """#if defined(_WIN32)
typedef unsigned long long SIZE_T;
#define ALIGN16 __declspec(align(16))
#else
typedef unsigned long SIZE_T;
#define ALIGN16 __attribute__((aligned(16)))
#endif
ALIGN16 static unsigned char backing[4][1024];
static int attempts, allocated, released, fail_at, invalid, next, active[4];
void begin_epoch(int failAt) {
    for (int i = 0; i < 4; i++) if (active[i]) invalid++;
    attempts = allocated = released = 0; fail_at = failAt;
}
int check_epoch(int expectedAttempts, int expectedAllocated, int expectedReleased) {
    return !invalid && attempts == expectedAttempts && allocated == expectedAllocated && released == expectedReleased;
}
static void* allocate(SIZE_T bytes) {
    if (++attempts == fail_at) return (void*)0;
    if (next == 4 || bytes > sizeof(backing[0])) { invalid++; return (void*)0; }
    active[next] = 1; allocated++; return backing[next++];
}
static void* grow(void* value, SIZE_T bytes) {
    if (++attempts == fail_at) return (void*)0;
    for (int i = 0; i < next; i++) {
        if (value == backing[i] && active[i] && bytes <= sizeof(backing[0])) return value;
    }
    invalid++; return (void*)0;
}
static void release(void* value) {
    if (!value) return;
    for (int i = 0; i < next; i++) {
        if (value == backing[i] && active[i]) { active[i] = 0; released++; return; }
    }
    invalid++;
}
#if defined(_WIN32)
typedef unsigned long DWORD;
void* GetProcessHeap(void) { return (void*)1; }
void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; return allocate(bytes); }
void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; return grow(value, bytes); }
int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; release(value); return 1; }
#else
void* malloc(SIZE_T bytes) { return allocate(bytes); }
void* realloc(void* value, SIZE_T bytes) { return value ? grow(value, bytes) : allocate(bytes); }
void free(void* value) { release(value); }
#endif"""

        RuntimeSupport.buildAndRunRuntimeWithNativeDependencies
            "interpolation-owned-allocation"
            [ "memory", "Std.Memory" ]
            source
            native
            (RuntimeSupport.expectExit 42)

    // A source-free consumer of a generic interpolation report: a real typed writer
    // error stops at a selected write after a written prefix, the computed owner hole
    // is released exactly once on both the failing and the successful route, and the
    // same consumer behaves identically after the library and Kernel sources are gone.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "BorrowCore")>]
    member _.``generic interpolation report surfaces typed sink failure and releases owners with sources deleted``() =
        let program =
            """module Main;
import Report.Model.{FreeCount, Report};
import Std.Kernel.Format.{DisplayFormat, TextWriter};
union SinkError { Full(i32) }
@move_only struct Item { Data: OwnedArray[u8]; Id: i32; }
conform Item to DisplayFormat
{
    func Display[W](self, change writer: W) fails W.Error requires W: TextWriter { try self.Id.Display(change writer); }
}
struct Sink { Writes: i32; FailAt: i32; Bytes: [u8; 32]; Count: usize; }
conform Sink to TextWriter
{
    type Error = SinkError;
    func Write(change self, text: StringView) fails SinkError
    {
        if self.Writes == self.FailAt { fail SinkError.Full(self.Writes); }
        self.Writes = self.Writes + 1;
        for value in text.AsBytes() { self.Bytes[self.Count] = value; self.Count = self.Count + 1; }
    }
}
func Make(id: i32, in storage: Allocator): Item
{
    let bytes = OwnedArray[u8].Create(1, |index| 0) catch { _ => panic, };
    return Item { Data: bytes, Id: id };
}
func Emit(change sink: Sink, in storage: Allocator): i32 fails SinkError
{
    try Report(change sink, Make(7), -0.0);
    return 0;
}
func Prefix(sink: Sink): bool
{
    let expected: [u8; 17] = [91, 55, 93, 32, 32, 32, 45, 48, 32, 49, 46, 50, 53, 32, 45, 48, 55];
    if sink.Count > 17 { return false; }
    var index: usize = 0;
    while index < sink.Count {
        if sink.Bytes[index] != expected[index] { return false; }
        index = index + 1;
    }
    return true;
}
func Run(in storage: Allocator): i32
{
    let start = FreeCount();
    var complete = Sink { Writes: 0, FailAt: -1, Bytes: [0; 32], Count: 0 };
    let succeeded = Emit(change complete) catch { .Full(_) => 1, };
    if succeeded != 0 or complete.Count != 17 or not Prefix(complete) { return 1; }
    if FreeCount() - start != 1 { return 2; }
    let before = FreeCount();
    var partial = Sink { Writes: 0, FailAt: 2, Bytes: [0; 32], Count: 0 };
    let failed = Emit(change partial) catch { .Full(at) => at + 100, };
    if failed != 102 or partial.Writes != 2 { return 3; }
    if partial.Count == 0 or partial.Count >= 17 or not Prefix(partial) { return 4; }
    if FreeCount() - before != 1 { return 5; }
    return 42;
}
export func Main(in storage: Allocator): i32 { return Run(); }"""

        let app = Helpers.tempKernelSourcePackage program
        let root = Path.GetDirectoryName app
        let library = Path.Combine(root, "report")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(library, "vendor")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        // Nested generic formatting: Report forwards to Inner, whose interpolation
        // captures the generic value by readonly view, a padded signed zero, a float
        // precision and a default signed zero, and writes through the caller's writer error.
        File.WriteAllText(
            librarySource,
            "@link(test) module Report.Model; import Std.Kernel.Format.{DisplayFormat, TextWriter}; export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap]; export func FreeCount(): i32 { return unsafe \"observe owner cleanup through the native test boundary\" { free_count() }; } func Inner[W, T](change writer: W, value: T, zero: f64) fails W.Error requires W: TextWriter, T: DisplayFormat { try $\"[{value}] {zero:>4} {1.25:.2} {zero}{value}\".Display(change writer); } export func Report[W, T](change writer: W, value: T, zero: f64) fails W.Error requires W: TextWriter, T: DisplayFormat { try Inner(change writer, value, zero); }"
        )

        let cSource = Path.Combine(library, "cleanup.c")

        let objectName =
            if OperatingSystem.IsWindows() then
                "cleanup.obj"
            else
                "cleanup.o"

        let cObject = Path.Combine(library, "vendor", objectName)

        File.WriteAllText(
            cSource,
            if OperatingSystem.IsWindows() then
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static unsigned char pool[4096]; static SIZE_T next; static int frees; void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; next = (next + 15) & ~(SIZE_T)15; if (next + bytes > sizeof(pool)) return (void*)0; void* result = pool + next; next += bytes; return result; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; frees += 1; return 1; } int free_count(void) { return frees; }"
            else
                "typedef unsigned long size_t; static unsigned char pool[4096]; static size_t next; static int frees; void* malloc(size_t bytes) { next = (next + 15) & ~(size_t)15; if (next + bytes > sizeof(pool)) return (void*)0; void* result = pool + next; next += bytes; return result; } void* realloc(void* value, size_t bytes) { (void)value; (void)bytes; return (void*)0; } void free(void* value) { (void)value; frees += 1; } int free_count(void) { return frees; }"
        )

        let start =
            ProcessStartInfo(Helpers.nativeCCompiler (), UseShellExecute = false, RedirectStandardError = true)

        Helpers.nativeCCompileArguments cSource cObject
        |> List.iter start.ArgumentList.Add

        use child = Process.Start start
        let error = child.StandardError.ReadToEnd()
        child.WaitForExit()
        Assert.True(child.ExitCode = 0, error)

        let target = Target.admittedHost () |> Helpers.get
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            $"""[package]
name = "reportmodel"
kind = "library"
root = "src"
[dependencies]
kernel = {{ path = "../Std.Kernel" }}
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Report.Model"]
[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.test.targets."{target.Triple}"]
order = [{{ input = "cleanup" }}]
[native.test.targets."{target.Triple}".inputs.cleanup]
kind = "object-file"
path = "vendor/{objectName}"
"""
        )

        File.AppendAllText(manifest, "report = { path = \"../report\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "reportmodel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(app, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let consumer = File.ReadAllText(Path.Combine(app, "src", "main.buk"))
        File.Delete librarySource
        File.Delete(Path.Combine(app, "src", "main.buk"))
        Directory.Delete(Path.Combine(root, "Std.Kernel", "src"), true)

        let bundle =
            [ StableKey.create "reportmodel" |> Helpers.get, Path.Combine(output, "reportmodel.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree target (SourceFileId.create 1) (Encoding.UTF8.GetBytes consumer) bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                [ cObject ]
                (Path.Combine(app, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``owner field reconstruction preserves payload and releases each allocation once``() =
        let source =
            """@link(test) module Main;

export extern unsafe func mark_cleanup(): C.Void [noalloc, no_panic, no_trap];
export extern unsafe func allocation_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func invalid_free_count(): i32 [noalloc, no_panic, no_trap];
@must_drop struct Holder {
    V: OwnedArray[i32]; Tag: i32;
    @cleanup func Close(take self) [noalloc, no_panic, no_trap] {
        unsafe "record semantic cleanup separately from allocation release" { mark_cleanup(); }
    }
}
func Set(change holder: Holder, take incoming: OwnedArray[i32]) { holder.V = take incoming; }
func Run(in storage: Allocator): i32 fails AllocError {
    let created = attempt OwnedArray[i32].Create(1, |index| 20);
    use original = Holder { V: try created, Tag: 0 };
    use rebuilt = take original with { Tag: 2 };
    let observer = rebuilt.V.AsSpan();
    let observed = match observer.GetChecked(0) { .Some(value) => value, .None => 0, };
    if rebuilt.Tag != 2 or observed != 20 { return 1; }
    let incoming = try OwnedArray[i32].Create(1, |index| 22);
    Set(change rebuilt, take incoming);
    unsafe "replacement releases old backing without cleaning the live holder" {
        if free_count() != 1 or cleanup_count() != 0 { return 6; }
    }
    return match rebuilt.V.GetChecked(0) { .Some(value) => observed + value, .None => 0, };
}
export func Main(in storage: Allocator): i32 {
    let payload = Run() catch { _ => 0, };
    unsafe "all owners and semantic cleanups have left Run" {
        if payload != 42 { return 1; }
        if allocation_count() != 2 { return 2; }
        if free_count() != 2 { return 3; }
        if cleanup_count() != 1 { return 4; }
        if invalid_free_count() != 0 { return 5; }
    }
    return payload;
}"""

        let native =
            """typedef unsigned long DWORD;
typedef unsigned long long SIZE_T;
__declspec(align(16)) static unsigned char backing[2][4096];
static int allocations, frees, cleanups, invalid_frees, released[2];
void mark_cleanup(void) { cleanups++; }
int allocation_count(void) { return allocations; }
int free_count(void) { return frees; }
int cleanup_count(void) { return cleanups; }
int invalid_free_count(void) { return invalid_frees; }
void* GetProcessHeap(void) { return (void*)1; }
void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) {
    (void)heap; (void)flags;
    if (allocations >= 2 || bytes > sizeof(backing[0])) return (void*)0;
    return backing[allocations++];
}
void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) {
    (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0;
}
int HeapFree(void* heap, DWORD flags, void* value) {
    (void)heap; (void)flags;
    for (int i = 0; i < allocations; i++) {
        if (value == backing[i] && !released[i]) { released[i] = 1; frees++; return 1; }
    }
    invalid_frees++; return 1;
}"""

        RuntimeSupport.buildAndRunRuntimeWithNative
            "owner-field-reconstruction"
            source
            native
            (RuntimeSupport.expectExit 42)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``contextual Drain and OwnedArray parameters preserve callback behavior``() =
        let source =
            "module Main; import Std.Kernel.{CapacityError, Rejected}; func Set(change total: i32, take value: i32) [noalloc, no_panic, no_trap] { total = value; return; }  func AddSeed(change total: i32, seed: i32, take value: i32) [noalloc, no_panic, no_trap] { if seed == 21 { Set(change total, take value); } return; } func Run(in storage: Allocator): i32 fails AllocError { let seed = 21; let values = try OwnedArray[i32].Create(2, [copy seed] |index| seed); var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => {}, }; var total = 0; items.Drain([change total, copy seed] |value| AddSeed(change total, seed, take value)); let first = match values.GetChecked(0) { .None => 0, .Some(value) => value, }; let second = match values.GetChecked(1) { .None => 0, .Some(value) => value, }; if first + second == 42 { return total; } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``native fixed-array type syntax reaches ordinary ABI planning``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Shape(values: [i32; 3], bytes: [u8; 4], nested: List[[u8; 4]]): i32 { return 42; } export func Main(): i32 { return 42; }"

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("[3 x i32]", llvm)
        Assert.Contains("[4 x i8]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``native fixed-array literals evaluate in ordinary code``() =
        let root =
            Helpers.tempKernelSourcePackage
                """module Main;
union Option[T] { None, Some(T) }
struct Cell { Value: i32; }
@move_only struct Owner { Value: i32; }
func Next(change count: i32): i32 { count = count + 1; return count; }
func Accept(values: [Cell; 3]): i32 { return 40; }
func Write(value: MutView[Cell]): i32 { value.Value = 42; return value.Value; }
export func Main(): i32
{
    var count = 0;
    var listed = [Cell { Value: 20 }, Cell { Value: 21 }, Cell { Value: 22 }];
    let repeated = [Next(change count); 3];
    let runtimeIndex: usize = 2;
    let indexed = repeated[runtimeIndex];
    let owners: [Owner; 1] = [Owner { Value: 7 }];
    let borrowedValue = owners[0].Value;
    let span = listed.AsSpan();
    let spanCount = span.Count();
    let foundValue = match listed.GetChecked(2) { .None => 0, .Some(value) => value.Value, };
    let missingValue = match listed.GetChecked(3) { .None => 1, .Some(value) => value.Value, };
    let changedValue = match listed.GetMutChecked(1) { .None => 0, .Some(value) => Write(value), };
    if count != 1 { return 0; }
    if indexed != 1 { return 0; }
    if borrowedValue != 7 { return 0; }
    if listed.Count() != 3 { return 0; }
    if repeated.Count() != 3 { return 0; }
    if spanCount != 3 { return 0; }
    if foundValue != 22 { return 0; }
    if missingValue != 1 { return 0; }
    if changedValue != 42 { return 0; }
    return Accept(listed) + 2;
}
"""

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Contains("insertvalue [3 x i32]", llvm)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``checked fixed-array access accepts nested places``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } struct Holder { Values: [Cell; 2]; } func Write(value: MutView[Cell]): i32 { value.Value = 20; return value.Value; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 1 }, Cell { Value: 22 }] }; let left = match holder.Values.GetMutChecked(0) { .None => 0, .Some(value) => Write(value), }; let right = match holder.Values.GetChecked(1) { .None => 0, .Some(value) => value.Value, }; return left + right; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``live fixed-array span blocks inline owner relocation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { Value: i32; } export func Main(): i32 { var values = [Cell { Value: 20 }, Cell { Value: 22 }]; let span = values.AsSpan(); values = [Cell { Value: 1 }, Cell { Value: 2 }]; return span.Count(); }"

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "fixed-array relocation was accepted while an inline-backed Span remained live"

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("Make()[0]"); InlineData("[42][0]"); InlineData("MakeHolder().Values[0]")>]
    [<InlineData("nested[0][0]")>]
    [<InlineData("Make()[(0 + 0)]"); InlineData("nested[Index()][Index()]")>]
    member _.``fixed-array index materializes general receivers and ordinary expressions``(access: string) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ Values: [i32; 1]; }} func Index(): usize {{ return 0; }} func Make(): [i32; 1] {{ return [42]; }} func MakeHolder(): Holder {{ return Holder {{ Values: [42] }}; }} export func Main(): i32 {{ let nested = [[42]]; return {access}; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("values[0] = 42;", "values[0]")>]
    [<InlineData("holder.Values[0] = 42;", "holder.Values[0]")>]
    [<InlineData("nested[0][0] = 42;", "nested[0][0]")>]
    [<InlineData("cells[0].Value = 42;", "cells[0].Value")>]
    [<InlineData("Set(change values[0]);", "values[0]")>]
    [<InlineData("Set(change nested[0][0]);", "nested[0][0]")>]
    [<InlineData("SetCell(change cells[0]);", "cells[0].Value")>]
    member _.``fixed-array indexed places mutate original storage``(operation: string, result: string) =
        let source =
            $"module Main; struct Holder {{ Values: [i32; 1]; }} @move_only struct Cell {{ Value: i32; }} func Set(change value: i32) {{ value = 42; }} func SetCell(change value: Cell) {{ value.Value = 42; }} export func Main(): i32 {{ var values = [0]; var holder = Holder {{ Values: [0] }}; var nested = [[0]]; var cells: [Cell; 1] = [Cell {{ Value: 0 }}]; {operation} return {result}; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<InlineData(0, false, true); InlineData(0, true, false); InlineData(1, false, false)>]
    [<InlineData(2, true, true); InlineData(3, true, true); InlineData(4, true, true)>]
    member _.``reservation kills end active and unactivated branches``(accessPoint: int, writes: bool, accepted: bool) =
        let point = PointId.create
        let loan = LoanId.create 1

        let place =
            { Root = LocalId.create 1
              Projections = [] }

        let input =
            { Points = [ 0..4 ] |> List.map point
              Edges =
                [ 0, 1; 0, 2; 1, 3; 1, 4 ]
                |> List.map (fun (left, right) -> point left, point right)
              Loans = []
              LoanUses = []
              LoanKills = [ 2; 3; 4 ] |> List.map (fun index -> loan, point index)
              ChangeReservations =
                [ { Loan = loan
                    Place = place
                    ReservedAt = point 0
                    ActivatedAt = Some(point 1)
                    CompletedAt = None } ]
              Accesses =
                [ { Point = point accessPoint
                    Place = place
                    Kind = if writes then WriteAccess else ReadAccess } ]
              DisjointPlaces = []
              AffineFacts = []
              DisjointLoans = []
              SameAuthorityLoans = []
              SharedStrongClaims = []
              SharedLoanBackings = []
              SharedBackingReleases = []
              LoanCarriers = []
              CrossingEvidence = []
              CrossingDemands = []
              SuspensionResumePolicy = SameExecutionContextSameNativeThread
              SuspensionDemands = []
              Backings = []
              PlaceBackings = []
              Invalidations = []
              RegionChildren = []
              Marks = []
              BackingsAfterMarks = []
              Rewinds = []
              SyntheticPoints = Set.empty }

        Assert.Equal(accepted, (Relations.solve input).Errors.IsEmpty)

        let afterKill =
            { input with
                Accesses = []
                LoanUses = [ loan, point 3 ] }

        Assert.False((Relations.solve afterKill).Errors.IsEmpty)

        let killedActivation =
            { input with
                Accesses = []
                LoanKills = [ loan, point 1 ] }

        Assert.False((Relations.solve killedActivation).Errors.IsEmpty)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("values[0] = values[0] + 1;")>]
    [<InlineData("Set(change values[0], values[0] + 1);")>]
    member _.``indexed mutation reserves its destination while reading the value``(operation: string) =
        let source =
            $"module Main; func Set(change target: i32, value: i32) {{ target = value; }} export func Main(): i32 {{ var values = [41]; {operation} return values[0]; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    // The indexed store lends its reserved element as the write's receiver and the
    // stored value as its argument (A13 receiver/argument window): a value that
    // changes the reserved array conflicts at the store (SEM125), like `Set` below.
    [<InlineData("values[0] = Reset(change values);", "SEM125")>]
    // The nested Change of the reserved array is rejected at the argument binder.
    [<InlineData("Set(change values[0], Reset(change values));", "SEM125")>]
    [<InlineData("values[0] = Consume(take values);", "SEM202|SEM117")>]
    member _.``indexed reservations reject overlapping writes and owner retirement``
        (operation: string, expected: string)
        =
        let source =
            $"module Main; func Reset(change values: [i32; 1]): i32 {{ values = [0]; return 42; }} func Consume(take values: [i32; 1]): i32 {{ return values[0]; }} func Set(change target: i32, value: i32) {{ target = value; }} export func Main(): i32 {{ var values = [41]; {operation} return 42; }}"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            let expectedIds = expected.Split('|')
            Assert.Contains(diagnostics, fun diagnostic -> Array.contains diagnostic.Id expectedIds)
        | Error error -> failwithf "expected borrow/ownership diagnostics, got %A" error
        | Ok _ -> failwith "overlapping indexed reservation was admitted"

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("Borrow(change holder)[0] = 42;")>]
    [<InlineData("Set(change Borrow(change holder)[0]);")>]
    member _.``returned mutable array views retain indexed authority``(operation: string) =
        let source =
            $"module Main; struct Holder {{ Values: [i32; 1]; }} func Borrow(change holder: Holder): MutView[[i32; 1]] {{ return holder.Values; }} func Set(change value: i32) {{ value = 42; }} export func Main(): i32 {{ var holder = Holder {{ Values: [0] }}; {operation} return holder.Values[0]; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``retained mutable array views reject overlapping independent authority``() =
        let source =
            "module Main; struct Holder { Values: [i32; 1]; } func Borrow(change holder: Holder): MutView[[i32; 1]] { return holder.Values; } func Set(change value: i32) { value = 42; } export func Main(): i32 { var holder = Holder { Values: [0] }; let first = Borrow(change holder); let second = Borrow(change holder); Set(change first[0]); Set(change second[0]); return 42; }"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | other -> failwithf "expected overlapping retained-view diagnostic, got %A" other

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``fixed-array nested index stores evaluate each index before the value``() =
        let source =
            "module Main; func Index(change trace: i32, digit: i32): usize { trace = trace * 10 + digit; return 0; } func Value(change trace: i32): i32 { trace = trace * 10 + 3; return 42; } export func Main(): i32 { var trace = 0; var values = [[0]]; values[Index(change trace, 1)][Index(change trace, 2)] = Value(change trace); if trace == 123 { return values[0][0]; } return 1; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    [<InlineData("let values = [0]; values[0] = 42;")>]
    [<InlineData("var values = [0]; Set(change values[0], change values[0]);")>]
    [<InlineData("var values = [0]; Consume(take values[0]);")>]
    [<InlineData("var values: [Cell; 1] = [Cell { Value: 0 }]; values[0] = Cell { Value: 42 };")>]
    member _.``fixed-array indexed places reject immutable overlap take and resource replacement``(operation: string) =
        let source =
            $"module Main; @must_drop struct Cell {{ Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ return; }} }} func Set(change left: i32, change right: i32) {{ left = right; }} func Consume(take value: i32) {{ value; }} export func Main(): i32 {{ {operation} return 42; }}"

        let root = Helpers.tempSourcePackage source

        match Service.emitLlvm (Path.Combine(root, "buk.toml")) with
        | Error(Helpers.Diagnosed _) -> ()
        | other -> failwithf "invalid indexed place did not reject at source binding: %A" other

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("1", "0"); InlineData("18446744073709551615", "1")>]
    member _.``fixed-array index checks ordinary bounds and arithmetic before access``(index: string, step: string) =
        let root =
            Helpers.tempSourcePackage
                $"module Main; func Make(): [i32; 1] {{ return [42]; }} export func Main(): i32 {{ let index: usize = {index}; let step: usize = {step}; return Make()[index + step]; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "BorrowCore")>]
    member _.``fixed-array temporary view permits immediate observation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @move_only struct Cell { Value: i32; } func Make(): [Cell; 1] { return [Cell { Value: 42 }]; } export func Main(): i32 { return Make()[0].Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(false, false); InlineData(false, true); InlineData(true, false); InlineData(true, true)>]
    member _.``fixed-array index admission preserves usize local and field neighbors``(field: bool, constant: bool) =
        let receiver = if field then "holder.Values" else "values"
        let keyword = if constant then "const" else "let"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ Values: [i32; 1]; }} export func Main(): i32 {{ let values = [42]; let holder = Holder {{ Values: [42] }}; {keyword} index: usize = 0; return {receiver}[index]; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("parameter"); InlineData("bound-call"); InlineData("nested-field"); InlineData("noncopy")>]
    member _.``fixed-array index admission preserves represented place families``(scenario: string) =
        let body =
            match scenario with
            | "parameter" -> "return Read(Make(), 0);"
            | "bound-call" -> "let values = Make(); return values[0];"
            | "nested-field" ->
                "let outer = Outer { Inner: Holder { Values: [42] } }; let index: usize = 0; return outer.Inner.Values[index];"
            | _ -> "let values: [Cell; 1] = [Cell { Value: 42 }]; let value = values[0]; return value.Value;"

        let root =
            Helpers.tempSourcePackage
                $"module Main; struct Holder {{ Values: [i32; 1]; }} struct Outer {{ Inner: Holder; }} @move_only struct Cell {{ Value: i32; }} func Make(): [i32; 1] {{ return [42]; }} func Read(values: [i32; 1], index: usize): i32 {{ return values[index]; }} export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``fixed-array direct indexing diagnoses constants and panics for runtime bounds``() =
        let runtime =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { let values = [20, 21, 22]; let index: usize = 3; return values[index]; }"

        let artifact =
            Service.build (Path.Combine(runtime, "buk.toml")) (Path.Combine(runtime, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

        let constant =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { let values = [20, 21, 22]; return values[3]; }"

        match Service.build (Path.Combine(constant, "buk.toml")) (Path.Combine(constant, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM219")
        | Error problem -> failwith $"constant bounds failure was not a user diagnostic: {problem}"
        | Ok _ -> failwith "constant out-of-bounds fixed-array index was accepted"

        let mixedExit =
            Helpers.tempSourcePackage
                "module Main; union E { Bad } func Read(values: [i32; 3], index: usize): i32 fails E { return values[index]; } export func Main(): i32 { return Read([40, 41, 42], 2) catch { .Bad => 0, }; }"

        let mixedContext = Helpers.semanticContext ()

        let mixedHir =
            Helpers.parse
                "module Main; union E { Bad } func Read(values: [i32; 3], index: usize): i32 fails E { return values[index]; } export func Main(): i32 { return Read([40, 41, 42], 2) catch { .Bad => 0, }; }"
            |> Binding.bindModule mixedContext
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins mixedContext))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins mixedContext)
            |> Helpers.get

        let mixedProgram = Hir.value mixedHir

        let readBody =
            mixedProgram.Bodies
            |> List.find (fun body -> body.FunctionId <> mixedProgram.MainFunctionId.Value)

        let panicFunctions, _ = Hir.exitFacts mixedHir
        Assert.Contains(readBody.FunctionId, panicFunctions)

        let mixedArtifact =
            Service.build (Path.Combine(mixedExit, "buk.toml")) (Path.Combine(mixedExit, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run mixedArtifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "LLVM")>]
    [<InlineData("\"\"", "0", -1)>]
    [<InlineData("\"A\"", "1", -1)>]
    [<InlineData("\"A\"", "9223372036854775808", -1)>]
    [<InlineData("\"A\"", "0", 65)>]
    [<InlineData("\"Bük\\n\"", "1", 195)>]
    member _.``checked StringView bytes guard backing reads``(text: string, index: string, expected: int) =
        let source =
            "module Main; union Option[T] { None, Some(T) } func Read(text: StringView, index: usize): Option[u8] { return text.GetByteChecked(index); } func Check(byte: u8): i32 { if byte == EXPECTED { return 42; } return 0; } export func Main(): i32 { return match Read(TEXT, INDEX) { .None => NONE, .Some(byte) => SOME, }; }"
                .Replace("TEXT", text)
                .Replace("INDEX", index)
                .Replace("EXPECTED", string (max 0 expected))
                .Replace("NONE", if expected < 0 then "42" else "0")
                .Replace("SOME", if expected < 0 then "0" else "Check(byte)")

        let root = Helpers.tempKernelSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // Check the general function as well: a constant caller may be optimized,
        // but the false bounds edge must bypass both address formation and load.
        Assert.Matches(
            @"(?s)br i1 %text_in_bounds, label %text_byte_present, label %text_byte_done.*?text_byte_present:.*?load i8, ptr %text_byte_address.*?br label %text_byte_done.*?text_byte_done:.*?phi ",
            llvm
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``UTF-8 text literal reaches native code as StringView``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Read(value: StringView, index: usize): Option[u8] { return value.GetByteChecked(index); } func Observe(value: StringView): u8 { if value.ByteLength() == 5 { return match Read(value, 1) { .None => 0, .Some(byte) => byte, }; } return 0; } export func Main(): i32 { if Observe(\"Bük\\n\") == 195 { return 42; } return 0; }"

        let manifest = Path.Combine(root, "buk.toml")
        let llvm = Service.emitLlvm manifest |> Helpers.get
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        // Linked modules may suffix an identified type while retaining its exact layout.
        Assert.Matches(@"%buk_string_view(?:\.[0-9]+)? = type \{ ptr, i64 \}", llvm)
        // Content-named (CS-NATIVE2): a linkonce_odr constant in an exactmatch COMDAT of its name.
        Assert.Matches(
            @"\$(__buk_lit_[0-9a-f]{64}) = comdat exactmatch[\s\S]*@\1 = linkonce_odr constant \[5 x i8\] c""B\\C3\\BCk\\0A"", comdat, align 1",
            llvm
        )

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``StringView bytes support functional iterator traversal``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Sum(value: StringView): usize { var total: usize = 0; for byte in value.AsBytes() { total = total + usize.From(byte); } return total; } export func Main(): i32 { if Sum(\"Buk\") == 290 { return 42; } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``for uses shared and mutable collection iterators``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[Cell].Create(2); values.AddReserved(Cell { Value: 19 }); values.AddReserved(Cell { Value: 21 }); for item in values.Mut() { item.Value = item.Value + 1; } var total: i32 = 0; for item in values { total = total + item.Value; } return total; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList requires a discharge policy for resource payloads``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } export func Main(): i32 { let items = SmallList[Resource, 1].Create(); return 0; }"

        let lookalike =
            Helpers.tempSourcePackage
                "module Main; interface Discharge[T] { func Discharge(take value: T); } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } enum Policy { Value } conform Policy to Discharge[Resource] { func Discharge(take value: Resource) { value.Close(); return; } } func Run(using policy: Policy): i32 { use items = SmallList[Resource, 1].Create(); return 42; } export func Main(): i32 { let policy = Policy.Value; return Run(policy: policy); }"

        for rejected in [ root; lookalike ] do
            match Service.build (Path.Combine(rejected, "buk.toml")) (Path.Combine(rejected, "out")) with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
            | result -> failwithf "expected SEM227 diagnostic, got %A" result

        let renamed =
            Helpers.tempSourcePackage
                "module Main; interface Dispose[T] { func Release(take value: T) [noalloc, no_panic, no_trap]; } @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } enum Policy { Value } conform Policy to Dispose[Resource] { func Release(take value: Resource) [noalloc, no_panic, no_trap] { value.Close(); return; } } func Run(using policy: Policy): i32 { use items = SmallList[Resource, 1].Create(); return 42; } export func Main(): i32 { let policy = Policy.Value; return Run(policy: policy); }"

        let artifact =
            Service.build (Path.Combine(renamed, "buk.toml")) (Path.Combine(renamed, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore")>]
    member _.``SmallList Drain infers mutable capture and preserves callback safety``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } func Add(change total: i32, take value: i32) [noalloc, no_panic, no_trap] { total = value; return; }  export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => {}, }; var total = 0; items.Drain(|take value| Add(change total, take value)); return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let unsafeRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } func Bad(take value: i32) { panic; }  export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => {}, }; items.Drain(|take value| Bad(take value)); return 0; }"

        match Service.build (Path.Combine(unsafeRoot, "buk.toml")) (Path.Combine(unsafeRoot, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | result -> failwithf "expected scoped-consumer safety diagnostic, got %A" result

        let allocatingRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; }  func Reserve(change values: List[i32]) { values.Reserve(1) catch { _ => {}, }; return; } func Run(in storage: Allocator): i32 fails AllocError { var collected = try List[i32].Create(0); var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => {}, }; items.Drain([change collected] |take value| Reserve(change collected)); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(allocatingRoot, "buk.toml")) (Path.Combine(allocatingRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let sharedRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; }  func Observe(expected: i32, take value: i32) [noalloc, no_panic, no_trap] { return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => {}, }; let expected = 42; items.Drain(|take value| Observe(expected, take value)); return expected; }"

        let sharedArtifact =
            Service.build (Path.Combine(sharedRoot, "buk.toml")) (Path.Combine(sharedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run sharedArtifact.ExecutablePath)

        let collisionRoot =
            Helpers.tempKernelSourcePackage
                "module Main; enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(42) catch { _ => {}, }; let value = 0; items.Drain([value] |take value| {}); return 0; }"

        match Service.build (Path.Combine(collisionRoot, "buk.toml")) (Path.Combine(collisionRoot, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM011")
        | result -> failwithf "expected duplicate closure binding diagnostic, got %A" result

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collection identities are admitted``() =
        let root =
            Helpers.tempKernelSourcePackage
                """module Main;
union Option[T] { None, Some(T) }
enum CapacityError { Full }
struct Rejected[T,E] { Value: T; Error: E; }

func Run(in storage: Allocator): i32 fails AllocError
{
    var small = SmallList[i32, 4].Create();
    small.Add(10) catch { _ => {}, };
    small.Add(11) catch { _ => {}, };
    small.Add(21) catch { _ => {}, };
    let smallFound = match small.GetChecked(2) { .None => 0, .Some(value) => value, };
    var smallTotal: i32 = 0;
    for value in small { smallTotal = smallTotal + value; }
    var values = try List[i32].Create(2);
    values.AddReserved(19);
    values.AddReserved(23);
    let owned = OwnedArray[i32].FromList(take values);
    let ownedFound = match owned.GetChecked(1) { .None => 0, .Some(value) => value, };
    var total: i32 = 0;
    for value in owned { total = total + value; }
    if small.IsEmpty() { return 0; }
    if small.Count() != 3 { return 0; }
    if small.Capacity() != 4 { return 0; }
    if smallFound != 21 { return 0; }
    if owned.IsEmpty() { return 0; }
    if owned.Count() != 2 { return 0; }
    if ownedFound != 23 { return 0; }
    return total;
}
export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 0, };
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays use direct shared iteration``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } export func Main(): i32 { let values = [20, 22]; var total = 0; for value in values { total = total + value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``fixed arrays expose mutable and consuming iteration``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { Value: i32; } export func Main(): i32 { var values = [Cell { Value: 19 }, Cell { Value: 21 }]; for value in values.Mut() { value.Value = value.Value + 1; } var total = 0; for value in take values { total = total + value.Value; } return total; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Add rejects capacity overflow``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } struct Holder { Items: SmallList[i32, 2]; }  func Mark(change value: bool) { value = true; return; } export func Main(): i32 { var items = SmallList[i32, 1].Create(); items.Add(7) catch { _ => {}, }; var rejected = false; items.Add(42) catch { _ => Mark(change rejected), }; items.Clear(); items.Add(42) catch { _ => {}, }; let removed = match items.Remove(0) { .None => 0, .Some(value) => value, }; var source = SmallList[i32, 3].Create(); source.Add(10) catch { _ => {}, }; source.Add(11) catch { _ => {}, }; source.Add(21) catch { _ => {}, }; var iter = source.IntoIter(); let first = match iter.Next() { .None => 0, .Some(value) => value, }; let second = match iter.Next() { .None => 0, .Some(value) => value, }; let third = match iter.Next() { .None => 0, .Some(value) => value, }; var holder = Holder { Items: SmallList[i32, 2].Create() }; holder.Items.Add(42) catch { _ => {}, }; let nested = match holder.Items.Remove(0) { .None => 0, .Some(value) => value, }; holder.Items.Clear(); if rejected { if items.IsEmpty() { if holder.Items.IsEmpty() { if nested == removed { if first + second + third == removed { return removed; } } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``SmallList Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } enum BoundsError { OutOfBounds } struct Rejected[T,E] { Value: T; Error: E; } @move_only struct Payload { Value: i32; }  func Recover(take failure: Rejected[Payload,BoundsError]): Payload { return take failure.Value; } export func Main(): i32 { var items = SmallList[Payload, 1].Create(); items.Add(Payload { Value: 11 }) catch { _ => {}, }; let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let unchanged = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if current == 31 { if rejected.Value == 42 { if unchanged == 31 { return 42; } } } } return 0; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Set preserves move-only ownership on success and rejection``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum BoundsError { OutOfBounds } struct Rejected[T,E] { Value: T; Error: E; } @move_only struct Payload { Value: i32; } func Recover(take failure: Rejected[Payload,BoundsError]): Payload { return take failure.Value; } func Run(in storage: Allocator): i32 fails AllocError { var source = try List[Payload].Create(1); source.AddReserved(Payload { Value: 11 }); var items = OwnedArray[Payload].FromList(take source); let replaced = items.Set(0, Payload { Value: 31 }) catch { failure => Recover(take failure), }; let rejected = items.Set(1, Payload { Value: 42 }) catch { failure => Recover(take failure), }; let current = match items.GetChecked(0) { .None => 0, .Some(value) => value.Value, }; if replaced.Value == 11 { if rejected.Value == 42 { if current == 31 { return 42; } } } return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collection allocation rejects byte-count overflow``() =
        let sources =
            [ "module Main; func Run(in storage: Allocator): i32 fails AllocError { let values = try List[i32].Create(18446744073709551615); return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 42, }; }"
              "module Main; func Initialize(index: usize): i32 { return 0; } func Run(in storage: Allocator): i32 fails AllocError { let values = try OwnedArray[i32].Create(18446744073709551615, Initialize); return 0; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 42, }; }" ]

        for index, source in sources |> List.indexed do
            let root = Helpers.tempKernelSourcePackage source

            let artifact =
                match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List AddReserved reservation violation enters controlled Panic``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
func Run(in storage: Allocator): i32 fails AllocError
{
    var values = try List[i32].Create(0);
    values.AddReserved(42);
    return 0;
}

export func Main(in storage: Allocator): i32
{
    return Run() catch { _ => 42, };
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``owned collections reclaim nested storage owners``() =
        let sources =
            [ "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { var outer = try List[List[i32]].Create(3); var first = try List[i32].Create(1); first.AddReserved(42); var second = try List[i32].Create(1); second.AddReserved(1); var third = try List[i32].Create(1); third.AddReserved(2); outer.AddReserved(take first); outer.AddReserved(take second); outer.AddReserved(take third); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { var source = try List[List[i32]].Create(3); var first = try List[i32].Create(1); first.AddReserved(42); var second = try List[i32].Create(1); second.AddReserved(1); var third = try List[i32].Create(1); third.AddReserved(2); source.AddReserved(take first); source.AddReserved(take second); source.AddReserved(take third); var outer = OwnedArray[List[i32]].FromList(take source); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { var outer = SmallList[List[i32], 2].Create(); return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"
              "module Main; union Option[T] { None, Some(T) } func Run(in storage: Allocator): i32 fails AllocError { let first = try List[i32].Create(1); let second = try List[i32].Create(1); let outer: [List[i32]; 2] = [take first, take second]; return 42; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }" ]

        for index, source in sources |> List.indexed do
            let root = Helpers.tempSourcePackage source

            let artifact =
                match Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
                | Ok artifact -> artifact
                | Error error -> failwith $"source {index}: {error}"

            let marker =
                if index < 2 then
                    "reclaim_element_value"
                else
                    "reclaim_inline_element"

            Assert.Contains(marker, (artifact.LlvmText.Value |> Helpers.get))
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``bounded and fixed owned collections expose checked mutable views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } enum CapacityError { Full } struct Rejected[T,E] { Value: T; Error: E; } struct Cell { Value: i32; }  func Write(cell: MutView[Cell], value: i32): i32 { cell.Value = value; return cell.Value; } func Run(in storage: Allocator): i32 fails AllocError { var small = SmallList[Cell, 2].Create(); small.Add(Cell { Value: 1 }) catch { _ => {}, }; small.Add(Cell { Value: 2 }) catch { _ => {}, }; let left = match small.GetMutChecked(1) { .None => 0, .Some(cell) => Write(cell, 20), }; var values = try List[Cell].Create(1); values.AddReserved(Cell { Value: 1 }); var owned = OwnedArray[Cell].FromList(take values); let right = match owned.GetMutChecked(0) { .None => 0, .Some(cell) => Write(cell, 22), }; return left + right; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``fixed-array index evaluates receiver then index exactly once``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Make(change trace: i32): [i32; 1] { trace = trace * 10 + 1; return [42]; } func Index(change trace: i32): usize { trace = trace * 10 + 2; return 0; } export func Main(): i32 { var trace = 0; let result = Make(change trace)[(Index(change trace) + 0)]; if trace == 12 { return result; } return 1; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``OwnedArray Create initializes once in ascending order``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Initialize(change next: usize, index: usize): i32 { if index != next { return 0; } next = next + 1; return 13; } func Run(in storage: Allocator): i32 fails AllocError { var next: usize = 0; var items = try OwnedArray[i32].Create(3, |index| Initialize(change next, index)); let empty = try OwnedArray[i32].Create(0, |index| Initialize(change next, index)); var total = 0; for item in take items { total = total + item; } if next != 3 { return 0; } return total + 3; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
