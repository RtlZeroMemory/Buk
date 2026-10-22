// What this file is:
// FFI, ABI and native-handle tests. `FfiTests` is one xUnit collection in that domain.
// What it does:
// Checks layout, linking, handle authority and host-side FFI admission.
// Why and how:
// These cases share compiler/FFI helpers but keep unique artifact directories so
// they can run beside other collections. Class-level Slice traits select product
// filters without replacing Category traits.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Base
open Buk.Project
open Buk.Semantics
open Buk.Mir
open Buk.Codegen
open Buk.Backend.Llvm
open Buk.Compiler
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "ffi")>]
type FfiTests() =
    let windowsTarget =
        { Triple = "x86_64-pc-windows-msvc"
          DataLayout = ""
          LinkerKind = "lld-link" }

    let bindFfiModule (context: SemanticContext) (tree: SyntaxTree) =
        let moduleName = tree.ModulePath |> List.map _.Text |> String.concat "."

        let authority =
            Ffi.grantRawFfi true "Buk.Tests" (Set.singleton moduleName) "Buk.Tests exact-module fixture"
            |> Helpers.get

        Binding.bindFfiModule "Buk.Tests" authority context tree

    [<Theory; Trait("Category", "Native"); Trait("Category", "SharedWeak")>]
    [<InlineData("nested-use-construction", 42, 1212, 4)>]
    [<InlineData("use-match-initializer", 142, 2, 1)>]
    [<InlineData("match-false", 107, 2, 1)>]
    [<InlineData("initializer-failure", 107, 2, 1)>]
    [<InlineData("owner-subject", 142, 22, 2)>]
    [<InlineData("scalar-subject", 142, 22, 2)>]
    [<InlineData("guard-subject", 142, 22, 2)>]
    [<InlineData("copy-field", 142, 22, 2)>]
    [<InlineData("initializer-panic", 0, 2, 1)>]
    [<InlineData("initializer-trap", 0, 0, 0)>]
    member _.``use construction preserves cleanup trace and backing balance``
        (caseName: string, expected: int, trace: int, count: int)
        =
        // Keep the original complete source/liveness behavior and add observations only
        // at the exact cleanup roles and at normal completion or the process boundary.
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let panic = caseName = "initializer-panic"
        let trap = caseName = "initializer-trap"
        let sourceName = if panic || trap then "initializer-failure" else caseName

        let original =
            File.ReadAllText(Path.Combine(repository, "tests/corpus/run/use-construction", sourceName + ".buk"))
            |> fun text ->
                if panic then
                    text.Replace("false => fail 7", "false => panic")
                elif trap then
                    text.Replace("false => fail 7", "false => trap")
                else
                    text

        let declarations =
            "@link(test) module Std.Kernel; union Option[T] { None, Some(T) } export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func counts_match(trace: i32, count: i32): i32 [noalloc, no_panic, no_trap];"

        let handleMarker = "unsafe \"observe exact Handle cleanup\" { mark_cleanup(2); } "
        let outerMarker = "unsafe \"observe exact Outer cleanup\" { mark_cleanup(1); } "

        let source =
            original
                .Replace("module Main;", declarations)
                .Replace("export func Main", "func OriginalMain")
                .Replace("{ self.C.Release(); }", "{ " + handleMarker + "self.C.Release(); }")
                .Replace("{ self.S.Release(); }", "{ " + handleMarker + "self.S.Release(); }")
                .Replace("{ EatH(take self.Inner); }", "{ " + outerMarker + "EatH(take self.Inner); }")
            + $"\nexport func Main(in storage: Allocator): i32 {{ let result = OriginalMain(); if result == {expected} {{ if unsafe \"observe balanced cleanup after the original scope\" {{ counts_match({trace}, {count}) }} == 1 {{ return 42; }} }} return 0; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let authority =
            Ffi.grantRawFfi true "Buk.Std.Kernel" (Set.singleton "Std.Kernel") "use construction counter fixture"
            |> Helpers.get

        let artifact =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                (Some authority)
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        Helpers.withArtifactRoot "use-construction-counter" (fun root ->
            let bukObject = Path.Combine(root, "buk.obj")
            let cSource = Path.Combine(root, "counter.c")
            let cObject = Path.Combine(root, "counter.obj")
            let executable = Path.Combine(root, "counter.exe")
            let bukObjects = NativeObjects.write bukObject artifact.Objects

            let termination =
                if OperatingSystem.IsWindows() then
                    "__declspec(dllimport) void ExitProcess(unsigned int); void terminate(int code) { ExitProcess(code); } "
                else
                    "void _Exit(int code); void terminate(int code) { _Exit(code); } "

            let counters =
                termination
                + "_Alignas(16) static unsigned char pool[4096]; static int allocations, frees, cleanups, trace, invalid; static int released; void mark_cleanup(int value) { cleanups++; trace = trace * 10 + value; "
                + (if trap then "terminate(44); " else "")
                + "} int counts_match(int expected_trace, int expected_count) { return !invalid && allocations == 1 && frees == 1 && trace == expected_trace && cleanups == expected_count; }"
            // One Shared control block is allocated in each original. Reject duplicate
            // reclamation and foreign pointers instead of letting a no-op free hide them.
            let allocation =
                if OperatingSystem.IsWindows() then
                    "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; allocations++; if (allocations != 1 || bytes > sizeof(pool)) { invalid = 1; return (void*)0; } return pool; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; if (value != pool || released) invalid = 1; released = 1; frees++; return 1; }"
                else
                    "typedef unsigned long size_t; void* malloc(size_t bytes) { allocations++; if (allocations != 1 || bytes > sizeof(pool)) { invalid = 1; return (void*)0; } return pool; } void free(void* value) { if (value != pool || released) invalid = 1; released = 1; frees++; }"

            // Panic reaches final reclaim after static cleanup; observe the complete
            // balance there before process termination. Any cleanup during Trap takes
            // a distinct exit, since Trap deliberately has no cleanup/reclaim promise.
            let allocation =
                if panic then
                    allocation.Replace("frees++;", "frees++; terminate(counts_match(2, 1) ? 42 : 43);")
                else
                    allocation

            File.WriteAllText(cSource, counters + allocation)

            let run tool arguments =
                let start =
                    ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

                arguments |> List.iter start.ArgumentList.Add
                use child = Process.Start start
                let errors = child.StandardError.ReadToEnd()
                child.WaitForExit()
                Assert.True(child.ExitCode = 0, errors)

            run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

            let plan =
                Service.createLinkPlanMany
                    (Target.admittedHost () |> Helpers.get)
                    (Helpers.nativeLinker ())
                    (bukObjects @ [ cObject ])
                    executable
                |> Service.verifyLinkPlan
                |> Helpers.get
                |> LinkPlan.value

            run plan.LinkerPath plan.Arguments
            let exit = Helpers.run executable

            if trap then
                Assert.NotEqual(0, exit)
                Assert.NotEqual(44, exit)
            else
                Assert.Equal(42, exit))

    [<Fact; Trait("Category", "MIR")>]
    member _.``retained flow proof invalidates a removed imported result provenance contract``() =
        let source =
            "@link(test) module Main; export extern unsafe func identity(pointer: Ptr[i32], count: C.Size): Ptr[i32]; func Prepare(value: i32): i32 { return value; } func Rebuild(values: Span[i32]): usize { unsafe \"the treaty preserves this live span and its bounded extent\" { let pointer = identity(values.AsPointer(), C.Size.From(values.Count())); let rebuilt = Span.FromRaw(pointer, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let bound = source |> Helpers.parse |> bindFfiModule context |> Helpers.get

        let imported =
            bound.ImportedFunctions |> List.find (fun row -> row.Name = "identity")

        let result = { Root = ResultRoot; Path = [] }
        let backing = { Root = ParameterRoot 0; Path = [] }

        let relations =
            RelationDescriptor.create [ SharedBorrow(result, [ backing ]); BackedBy(result, [ backing ]) ]
            |> Helpers.get

        let hir proof =
            let imports =
                bound.ImportedFunctions
                |> List.map (fun row ->
                    if row.FunctionId <> imported.FunctionId then
                        row
                    else
                        { row with
                            Ffi =
                                row.Ffi
                                |> Option.map (fun ffi ->
                                    { ffi with
                                        TreatyIdentity = Some "sha256:treaty"
                                        ResultProvenance = proof })
                            Relations = relations })

            { bound with
                ImportedFunctions = imports }
            |> EntryPoint.validateExecutable builtins
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let good =
            hir (
                Some
                    { BackingParameter = 0
                      LengthParameter = 1 }
            )

        let bad = hir None
        let goodFunctions = (MirLowering.lower builtins good).Functions
        let badFunctions = (MirLowering.lower builtins bad).Functions
        Assert.Equal<MirFunction list>(goodFunctions, badFunctions)
        // SemanticGeneric reuse is Production's Verified(function) family (decision VC1, T4.8):
        // one retained executor serves both requests, as a host's workspace executor does.
        let mutable verified = 0L

        let instantiate (queries: QueryExecutor) generic =
            queries.BeginRequest()

            let work =
                MirWork.ofExecutor queries System.Threading.CancellationToken.None "test" true ignore ignore

            let counted =
                { work with
                    Families =
                        { new IMirFamilies with
                            member _.Retained = work.Families.Retained

                            member _.Product<'T>
                                (
                                    key: unit -> string,
                                    compute: unit -> 'T,
                                    fingerprint: 'T -> ContentHash,
                                    ?current: 'T -> bool
                                ) =
                                work.Families.Product(key, compute, fingerprint, ?current = current)

                            member _.MarkTransient() = work.Families.MarkTransient()

                            member _.Count name =
                                if name = "functions-verified" then
                                    verified <- verified + 1L } }

            queries.EvaluateOrRaise(
                QueryKey.create ("InstantiateMir:test@" + string (System.Guid.NewGuid())),
                System.Threading.CancellationToken.None,
                (fun () -> Pipeline.instantiateWithWork Production counted generic),
                (fun _ -> ContentHash.ofString (string (System.Guid.NewGuid()))),
                QueryAccounting.Internal,
                QueryTransience.Scope
            )

        let retained = QueryExecutor(retained = true)
        instantiate retained (Pipeline.lower builtins good) |> Helpers.get |> ignore
        let original = verified
        Assert.True(original > 0L)
        verified <- 0L
        instantiate retained (Pipeline.lower builtins good) |> Helpers.get |> ignore
        // Prepare and Rebuild are reused: only transient products are verified again.
        Assert.True(verified < original, $"{verified} of {original}")

        let reject (queries: QueryExecutor) =
            let generic = Pipeline.lower builtins bad

            match instantiate queries generic with
            | Error(SourceViolation violation as rejection) ->
                Assert.Equal("MIR083 raw reconstruction is missing provenance", violation.VerifierProblem)
                let located = Pipeline.locateSourceViolation generic violation
                let rule = List.exactlyOne located.LocatedRules
                Assert.Equal(RawReconstructionUnproven MissingProvenance, rule.Violation.Rule)
                Assert.True(rule.PointOrigin.IsSome)

                let diagnostics =
                    let sourceText = Helpers.source source

                    match
                        MirSourceDiagnostics.failure sourceText generic rejection
                        |> CompilerFailure.localize (PackageSources.single "" "main.buk" sourceText)
                    with
                    | Helpers.Diagnosed values -> values
                    | other -> failwithf "expected located source diagnostic, got %A" other

                violation, located, diagnostics
            | other -> failwithf "expected MIR083 source rejection, got %A" other

        let cold = reject (QueryExecutor())
        let reused = reject retained
        Assert.Equal(cold, reused)
        let _, _, diagnostics = reused
        let diagnostic = List.exactlyOne diagnostics
        Assert.Equal("SEM397", diagnostic.Id)
        Assert.True(diagnostic.Range.IsSome)

    // PERF-REDUNDANT-001 T1.15: authority facts are shared by package content. A second load
    // of unchanged packages derives nothing; editing one Std source re-derives only its package.
    [<Fact; Trait("Category", "Projection")>]
    member _.``authority facts are keyed by package content and an edit invalidates only its package``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-authority-facts-" + Guid.NewGuid().ToString("N"))

        Helpers.copyStdPackage "Std.Kernel" (Path.Combine(root, "Std.Kernel"))
        Helpers.copyStdPackage "Std.Memory" (Path.Combine(root, "Std.Memory"))

        try
            let target = Target.admittedHost () |> Helpers.get

            let load () =
                Loader.load (Path.Combine(root, "Std.Memory", "buk.toml")) target "debug" "test"
                |> Helpers.get

            let cache = FfiBindgen.AuthorityFactCache(64)

            let facts snapshot =
                AuthorityScope.packages snapshot
                |> List.map (fun (package: WorkspaceSnapshot) ->
                    package.Manifest.Name, cache.Facts(System.Threading.CancellationToken.None, package))

            let original = facts (load ())
            Assert.Equal<string list>([ "Buk.Std.Kernel"; "Buk.Std.Memory" ], original |> List.map fst |> List.sort)
            Assert.Equal(2L, cache.Derivations)
            // A new load is new snapshot objects over the same content: both packages hit.
            Assert.Equal<(string * FfiBindgen.AuthorityFacts) list>(original, facts (load ()))
            Assert.Equal(2L, cache.Derivations)

            let source =
                Directory.GetFiles(Path.Combine(root, "Std.Memory", "src"), "*.buk", SearchOption.AllDirectories)
                |> Array.sort
                |> Array.head

            File.AppendAllText(source, "\n// edited\n")
            let edited = AuthorityScope.packages (load ())

            let named name =
                edited |> List.find (fun package -> package.Manifest.Name = name)

            Assert.True(cache.Contains(named "Buk.Std.Kernel"))
            Assert.False(cache.Contains(named "Buk.Std.Memory"))

            facts (load ()) |> ignore
            Assert.Equal(3L, cache.Derivations)

            // The table is bounded: with room for one package, the least recently used entry
            // is evicted and re-derived on its next use.
            let bounded = FfiBindgen.AuthorityFactCache(1)
            let packages = AuthorityScope.packages (load ())

            for package in packages @ packages do
                bounded.Facts(System.Threading.CancellationToken.None, package) |> ignore

            Assert.Equal(4L, bounded.Derivations)
            Assert.True(bounded.Contains(List.last packages))
            Assert.False(bounded.Contains(List.head packages))
        finally
            Directory.Delete(root, true)

    [<Fact>]
    member _.``toolchain fingerprinting does not buffer the linker executable``() =
        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return 0; }"

        try
            let manifest = Path.Combine(root, "buk.toml")

            File.AppendAllText(manifest, "\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n")

            let allocatedForGrant () =
                let before = GC.GetAllocatedBytesForCurrentThread()
                let result = Service.grantResolvedAuthority manifest [ "test" ]
                let allocated = GC.GetAllocatedBytesForCurrentThread() - before
                result |> Helpers.get |> ignore
                allocated

            // Warm assembly/JIT and file-system setup before measuring the repeat
            // request used by native tests. The former linker buffer alone was 69 MB.
            allocatedForGrant () |> ignore
            let allocated = allocatedForGrant ()
            Assert.True(allocated < 8L * 1024L * 1024L, $"repeat grant allocated {allocated} bytes")
        finally
            Directory.Delete(root, true)

    [<Theory; InlineData("windows"); InlineData("linux"); Trait("Category", "Projection")>]
    member _.``native handle destruction requires final exclusive unsafe authority``(targetSource: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        for package, operations in
            [ "Files", [ "CloseFile", "NativeFileHandle"; "CloseFind", "NativeFindHandle" ]
              "Process",
              [ "CloseProcess", "NativeProcessHandle"
                if targetSource = "linux" then
                    "WaitProcess", "NativeProcessHandle" ] ] do
            let source =
                File.ReadAllText(Path.Combine(repository, "lib", "Std.Sys." + package, "src", targetSource + ".buk"))

            for operation, handle in operations do
                for parameters, body, expected in
                    [ "handle: " + handle, $"{operation}(handle); {operation}(handle);", Some "SEM240"
                      "change handle: " + handle, $"{operation}(change handle);", Some "SEM240"
                      "handle: " + handle,
                      $"unsafe \"compile-only Look authority probe\" {{ {operation}(change handle); }}",
                      Some "SEM122"
                      "change handle: " + handle,
                      $"unsafe \"caller grants the final exclusive access required by this native operation\" {{ {operation}(change handle); }}",
                      None ] do
                    let context = Helpers.semanticContext ()
                    let probe = source + $"\nexport func Probe({parameters}) {{ {body} }}"

                    match probe |> Helpers.parse |> bindFfiModule context, expected with
                    | Error diagnostics, Some id ->
                        Assert.Contains(
                            diagnostics,
                            fun diagnostic -> diagnostic.Id = id && diagnostic.Stage = "binding"
                        )
                    | Ok _, None -> ()
                    | result, _ ->
                        failwithf "%s %s %s: expected %A, got %A" targetSource operation parameters expected result

            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context
            let bound = source |> Helpers.parse |> bindFfiModule context |> Helpers.get

            let hir =
                Hir.lower { Module = bound; Main = None }
                |> Hir.verifyLibrary builtins
                |> Helpers.get

            let key = StableKey.create ("Buk.Tests." + package) |> Helpers.get

            let native =
                Projection.nativeCompanion
                    [ StableKey.create ("Buk.Tests." + package + "/native/system") |> Helpers.get ]

            let signer, trust = ProjectionAuthority.createEphemeral ()

            let directory =
                Path.Combine(Path.GetTempPath(), "buk-handle-contract-" + Guid.NewGuid().ToString("N"))

            Directory.CreateDirectory directory |> ignore
            let path = Path.Combine(directory, "handles.bki")

            Projection.projectModule
                key
                "handles"
                builtins
                bound
                hir
                (Helpers.contracts builtins hir)
                []
                None
                (Some native)
            |> Result.bind (Projection.emit signer path)
            |> Helpers.get
            |> ignore

            let declarations =
                Projection.openBundle path
                |> Result.bind (Projection.authenticate trust key "handles")
                |> Result.bind Projection.verify
                |> Helpers.get
                |> Projection.declarations

            for operation, _ in operations do
                match (declarations |> List.find (fun declaration -> declaration.Name = operation)).Shape with
                | FunctionDeclaration callable ->
                    Assert.True(callable.UnsafeCallerObligation)
                    Assert.Equal(Change, callable.Parameters.Head.Mode)
                | _ -> Assert.Fail("native operation must project its callable contract")

    [<Theory;
      InlineData("opened");
      InlineData("opened.AssumeNonNull().Reinterpret[u8]().Reinterpret[C.Void]().Nullable()");
      InlineData("opened.AssumeNonNull().Reinterpret[u8]().Offset(0).Reinterpret[C.Void]().Nullable()");
      Trait("Category", "MIR");
      Trait("Category", "Semantics")>]
    member _.``native opaque handle results do not borrow the input pathname``(expression: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse (
                $"@link(test) module Main; export extern unsafe func Open(path: Ptr[u8]): NullableMutPtr[C.Void]; @move_only opaque Handle: NullableMutPtr[C.Void]; @move_only struct OpenResult {{ Value: Handle; Error: i32; }} func OpenHandle(path: Span[u8]): OpenResult {{ unsafe \"the native open operation returns a distinct handle\" {{ let opened = Open(path.AsPointer()); return OpenResult {{ Value: Handle {{ Value: {expression} }}, Error: 0 }}; }} }} export func Main(): i32 {{ return 42; }}"
            )
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        Assert.Contains(
            Owned { Root = ResultRoot; Path = [] },
            RelationDescriptor.relations (Helpers.admittedRelations builtins hir "OpenHandle")
        )

        hir
        |> Pipeline.lower builtins
        |> MirText.instantiate
        |> Result.bind MirText.specialize
        |> Result.bind MirText.primitive
        |> Result.bind MirText.codegenReady
        |> Helpers.get
        |> ignore

    [<Theory;
      InlineData(false, false);
      InlineData(true, false);
      InlineData(false, true);
      InlineData(true, true);
      Trait("Category", "MIR")>]
    member _.``owned arrays of intrinsic string views retain their backing``(escape: bool, wrapped: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let parameter, setup, view =
            if escape then
                "", "var bytes = try List[u8].Create(1); bytes.AddReserved(65);", "bytes.AsSpan()"
            else
                "bytes: Span[u8], ", "", "bytes"

        let resultType, resultValue =
            let array = "try OwnedArray[StringView].Create(1, |index| Echo(Text(" + view + ")))"

            if wrapped then
                "Holder", "Holder { Values: " + array + " }"
            else
                "OwnedArray[StringView]", array

        let hir =
            Helpers.parse (
                $"module Main; struct Holder {{ Values: OwnedArray[StringView]; }} func Text(bytes: Span[u8]): StringView {{ unsafe \"the fixture supplies valid UTF8\" {{ return StringView.FromTrustedUtf8(bytes); }} }} func Echo(text: StringView): StringView {{ return text; }} func Pack({parameter}in storage: Allocator): {resultType} fails AllocError {{ {setup} return {resultValue}; }} export func Main(): i32 {{ return 42; }}"
            )
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        for name in [ "Text"; "Echo" ] do
            Assert.Contains(
                SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]),
                RelationDescriptor.relations (Helpers.admittedRelations builtins hir name)
            )

        let result =
            hir
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        match escape, result with
        | false, Ok ready ->
            let pack = (Hir.value hir).Bodies |> List.find (fun body -> body.Name = "Pack")

            let body =
                (Pipeline.value ready).Functions
                |> List.find (fun body -> body.FunctionId = pack.FunctionId)

            let local, initialized =
                body.Blocks
                |> List.collect _.Instructions
                |> List.pick (function
                    | (MirInitializeLocal(local, ({ Kind = MirInvokeSuccess _ } as value)) | MirStoreLocal(local,
                                                                                                           ({ Kind = MirInvokeSuccess _ } as value))) ->
                        Some(local, value)
                    | _ -> None)

            for delayed in [ false; true ] do
                let rec substitute (value: MirValue) =
                    match value.Kind with
                    | MirLoadLocal candidate when candidate = local -> initialized
                    | MirTransfer(_, _, { Kind = MirLoadLocal candidate }) when candidate = local -> initialized
                    | MirTransfer(retires, cleanup, nested) ->
                        { value with
                            Kind = MirTransfer(retires, cleanup, substitute nested) }
                    | MirProduct(typeId, fields) ->
                        { value with
                            Kind =
                                MirProduct(typeId, fields |> List.map (fun (field, nested) -> field, substitute nested)) }
                    | _ -> value

                let rewriteBlock (block: MirBlock) =
                    let instructions =
                        block.Instructions
                        |> List.collect (function
                            | (MirInitializeLocal(candidate, _) | MirStoreLocal(candidate, _)) as instruction when
                                candidate = local
                                ->
                                if delayed then
                                    [ MirEvaluate
                                          { Kind = MirUnitConstant
                                            Type = builtins.Unit }
                                      instruction ]
                                else
                                    []
                            | (MirInitializeLocal(target, value) | MirStoreLocal(target, value)) when not delayed ->
                                [ MirStoreLocal(target, substitute value) ]
                            | instruction -> [ instruction ])

                    { block with
                        Instructions = instructions
                        Terminator =
                            match block.Terminator with
                            | Some(MirReturn value) when not delayed -> Some(MirReturn(substitute value))
                            | other -> other }

                let rewriteBody (body: MirFunction) =
                    if body.FunctionId = pack.FunctionId then
                        { body with
                            Blocks = List.map rewriteBlock body.Blocks }
                    else
                        body

                let forged =
                    Pipeline.tryAdmitCodegenReadyUnchecked
                        (fun program ->
                            { program with
                                Functions = List.map rewriteBody program.Functions })
                        ready

                match forged with
                | Error message -> Assert.StartsWith("MIR061", message)
                | Ok _ -> failwith "unmaterialized or delayed initializer result was admitted"
        | true, Error message -> Assert.StartsWith("MIR061", message)
        | _ -> failwithf "Expected escape=%b, got %A" escape result

    // Lending the write token to Inspect while the call already holds its exclusive
    // pointer is the argument rule's conflict (MIR066), found first (BORROW-OWNERS-002).
    [<Theory;
      InlineData("buffer.Count()", true, "");
      InlineData("match buffer.AsSpan().AsPointer().Read() { _ => EmptyCount, }", false, "MIR061");
      InlineData("Inspect(buffer).Count()", false, "MIR066");
      Trait("Category", "MIR")>]
    member _.``native pointer calls distinguish descriptor metadata from backing reads``
        (count: string, accepted: bool, expected: string)
        =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let result =
            Helpers.parse
                $"@link(test) module Main; const EmptyCount: usize = 0; export extern unsafe func Read(bytes: MutPtr[u8], count: C.Size): i32; func Inspect(buffer: MutableSpan[u8]): Span[u8] {{ unsafe \"the span proves readable backing\" {{ buffer.AsSpan().AsPointer().Read(); }} return buffer.AsSpan(); }} func Probe(change buffer: MutableSpan[u8]): i32 {{ unsafe \"the exclusive pointer remains valid throughout the synchronous call\" {{ return Read(buffer.AsPointer(), C.Size.From({count})); }} }} export func Main(): i32 {{ return 42; }}"
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        match accepted, result with
        | true, Ok _ -> ()
        | false, Error message -> Assert.StartsWith(expected, message)
        | _ -> failwithf "Expected accepted=%b, got %A" accepted result

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR")>]
    member _.``stored mutable pointers preserve backing through helper results``(invalidate: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context
        let transition = if invalidate then "try bytes.Reserve(1);" else ""

        let result =
            Helpers.parse
                $"module Main; struct Carrier {{ Pointer: MutPtr[u8]; }} func Extract(change value: Carrier): MutPtr[u8] {{ return value.Pointer; }} func Forward(change value: Carrier): MutPtr[u8] {{ return Extract(change value); }} func Probe(in storage: Allocator): u8 fails AllocError {{ var bytes = try List[u8].Create(1); bytes.AddReserved(42); var value = Carrier {{ Pointer: unsafe \"the live mutable span establishes the pointer backing\" {{ bytes.AsMutableSpan().AsPointer() }} }}; let pointer = Forward(change value); {transition} unsafe \"the stored pointer retains its original backing\" {{ return pointer.Read(); }} }} export func Main(): i32 {{ return 42; }}"
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        match invalidate, result with
        | false, Ok _ -> ()
        | true, Error message -> Assert.StartsWith("MIR061", message)
        | _ -> failwithf "Expected invalidate=%b, got %A" invalidate result

    [<Fact; Trait("Category", "MIR")>]
    member _.``owned array initialization retains borrowed raw pointer backing``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        Helpers.parse
            "module Main; unsafe func Pointer(values: Span[u8], index: usize): NullablePtr[u8] { unsafe \"the input span retains the pointed storage\" { return values.AsPointer().Offset(index).Nullable(); } } func Run(values: Span[u8], in storage: Allocator): usize fails AllocError { let pointers = try OwnedArray[NullablePtr[u8]].Create(values.Count(), |index| unsafe \"each pointer borrows the live input span\" { Pointer(values, index) }); return pointers.Count(); } export func Main(): i32 { return 42; }"
        |> bindFfiModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Result.map (Pipeline.lower builtins)
        |> Result.bind MirText.instantiate
        |> Result.bind MirText.specialize
        |> Result.bind MirText.primitive
        |> Result.bind MirText.codegenReady
        |> Helpers.get
        |> ignore

    [<Theory;
      InlineData("escape", "MIR061");
      InlineData("reserve", "MIR061");
      InlineData("reserve-checked", "MIR061");
      InlineData("mutable-alias-reserve", "MIR061");
      InlineData("mutable-alias-release", "");
      InlineData("helper-reserve", "MIR061");
      InlineData("helper-release", "");
      InlineData("alias-diamond", "");
      InlineData("alias-diamond-loop", "");
      InlineData("alias-depth", "MIR061");
      InlineData("stable-reserve", "MIR061");
      InlineData("stable-release", "");
      InlineData("stable-table-release", "MIR061");
      InlineData("release-before-span", "MIR061");
      InlineData("iteration-keeps-storage", "");
      InlineData("release-array", "");
      Trait("Category", "MIR")>]
    member _.``initialized pointer arrays preserve original backing after extraction``
        (scenario: string, expected: string)
        =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let rawAuthority =
            Ffi.grantRawFfi true "Buk.Std.Kernel" (Set.singleton "Std.Kernel") "pointer array fixture"
            |> Helpers.get

        let finish =
            match scenario with
            | "alias-diamond"
            | "alias-diamond-loop"
            | "alias-depth" ->
                let count = if scenario = "alias-depth" then 100 else 24

                // A loop makes the body's flow cyclic, so the recovery cannot take a
                // repeated step once by flow acyclicity alone (C33 round 3).
                let loop =
                    if scenario = "alias-diamond-loop" then
                        "var round: u8 = 0; while round < 2 { round = round + 1; }"
                    else
                        ""

                let aliases =
                    [ for index in 1..count -> $"let p{index} = Choose(true, p{index - 1}, p{index - 1});" ]
                    |> String.concat " "

                $"{loop} unsafe \"the alias graph retains the pointer table\" {{ let p0 = pointers.AsSpan().AsPointer(); {aliases} let pointer = p{count}.Read().AssumeNonNull(); return pointer.Read(); }}"
            | "escape" -> "return pointers;"
            | "reserve" ->
                "let pointer = unsafe \"the array contains initialized pointers\" { pointers.AsSpan().AsPointer().Read().AssumeNonNull() }; try bytes.Reserve(1); unsafe \"the original backing must still be live\" { return pointer.Read(); }"
            | "reserve-checked" ->
                "let loaded: NullablePtr[u8] = match pointers.GetChecked(0) { .None => trap, .Some(value) => value, }; let pointer = unsafe \"the initialized pointer is nonnull\" { loaded.AssumeNonNull() }; try bytes.Reserve(1); unsafe \"the original backing must still be live\" { return pointer.Read(); }"
            | "mutable-alias-reserve"
            | "mutable-alias-release" ->
                let transition =
                    if scenario = "mutable-alias-reserve" then
                        "try bytes.Reserve(1);"
                    else
                        "Dispose(take pointers);"

                $"unsafe \"the array contains initialized pointers\" {{ var table = pointers.AsSpan().AsPointer(); let alias = table; let pointer = alias.Read().AssumeNonNull(); {transition} return pointer.Read(); }}"
            | "helper-reserve"
            | "helper-release" ->
                let transition =
                    if scenario = "helper-reserve" then
                        "try bytes.Reserve(1);"
                    else
                        "Dispose(take pointers);"

                $"unsafe \"the helper returns the table address\" {{ let table = Table(pointers.AsSpan()); let pointer = table.Read().AssumeNonNull(); {transition} return pointer.Read(); }}"
            | "stable-reserve"
            | "stable-release" ->
                let transition =
                    if scenario = "stable-reserve" then
                        "try bytes.Reserve(1);"
                    else
                        "Dispose(take pointers);"

                $"unsafe \"the array contains initialized pointers\" {{ let pointer = pointers.StablePointer().Read().AssumeNonNull(); {transition} return pointer.Read(); }}"
            | "stable-table-release" ->
                "unsafe \"the table pointer must retain the array allocation\" { let table = pointers.StablePointer(); Dispose(take pointers); return table.Read().AssumeNonNull().Read(); }"
            | "release-before-span" ->
                "let addresses = pointers.AsSpan(); Dispose(take pointers); unsafe \"the span must retain the array allocation\" { return addresses.AsPointer().Read().AssumeNonNull().Read(); }"
            | "iteration-keeps-storage" ->
                "let addresses = pointers.AsSpan(); var last: u8 = 0; for item in take pointers { unsafe \"the iterator allocation must remain live until its actual reclaim\" { last = addresses.AsPointer().Read().AssumeNonNull().Read(); } } return last;"
            | _ ->
                "let pointer = unsafe \"the array contains initialized pointers\" { pointers.AsSpan().AsPointer().Read().AssumeNonNull() }; Dispose(take pointers); unsafe \"releasing the pointer array does not release the byte owner\" { return pointer.Read(); }"

        let resultType =
            if scenario = "escape" then
                "OwnedArray[NullablePtr[u8]]"
            else
                "u8"

        let pointerBinding = if scenario.StartsWith("stable-") then "var" else "let"

        let tableHelper =
            "func Choose(condition: bool, left: Ptr[NullablePtr[u8]], right: Ptr[NullablePtr[u8]]): Ptr[NullablePtr[u8]] { if condition { return left; } return right; } unsafe func Table(values: Span[NullablePtr[u8]]): Ptr[NullablePtr[u8]] { unsafe \"the span retains the pointer table\" { return values.AsPointer(); } }"

        let result =
            Helpers.parse
                $"module Std.Kernel; union Option[T] {{ None, Some(T) }} {tableHelper} func Dispose(take values: OwnedArray[NullablePtr[u8]]) {{ }} unsafe func Pointer(values: Span[u8], index: usize): NullablePtr[u8] {{ unsafe \"the input span retains the pointed storage\" {{ return values.AsPointer().Offset(index).Nullable(); }} }} func Run(replace: bool, in storage: Allocator): {resultType} fails AllocError {{ var bytes = try List[u8].Create(1); bytes.AddReserved(42); let values = bytes.AsSpan(); {pointerBinding} pointers = try OwnedArray[NullablePtr[u8]].Create(1, |index| unsafe \"each pointer borrows the live input span\" {{ Pointer(values, index) }}); {finish} }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                (Some rawAuthority)
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        match expected, result with
        | "", Ok _ -> ()
        | prefix, Error message when prefix <> "" -> Assert.StartsWith(prefix, message)
        | _, Ok _ -> failwithf "Expected %s rejection, reached codegen" expected
        | _, Error message -> failwith message

    [<Theory;
      InlineData("move", true);
      InlineData("release", false);
      InlineData("product", true);
      InlineData("shared", true);
      InlineData("shared-release", false);
      InlineData("shared-retained", true);
      InlineData("shared-final-release", false);
      InlineData("shared-unrelated-retain", false);
      InlineData("replace", false);
      InlineData("conditional-replace", false);
      InlineData("conditional-control", true);
      InlineData("return-product", false);
      InlineData("escape", false);
      Trait("Category", "MIR")>]
    member _.``stable array backing follows its transferred owner``(scenario: string, accepted: bool) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let authority =
            Ffi.grantRawFfi true "Buk.Std.Kernel" (Set.singleton "Std.Kernel") "stable array transfer fixture"
            |> Helpers.get

        let resultType, finish =
            match scenario with
            | "move" -> "u8", "let moved = StorageOwner { Storage: take items }; return pointer.Read();"
            | "release" ->
                "u8",
                "let moved = StorageOwner { Storage: take items }; Dispose(take moved.Storage); return pointer.Read();"
            | "product" ->
                "u8", "let pair = Pair { Pointer: pointer, Storage: take items }; return pair.Pointer.Read();"
            | "shared"
            | "shared-release"
            | "shared-final-release"
            | "shared-unrelated-retain"
            | "shared-retained" ->
                let transition =
                    if scenario = "shared-final-release" then
                        "use retained = owner.Retain(); owner.Release(); retained.Release();"
                    elif scenario = "shared-unrelated-retain" then
                        "use unrelated = try Shared[u8].Create(seed); use retained = unrelated.Retain(); owner.Release();"
                    elif scenario = "shared-retained" then
                        "use retained = owner.Retain(); owner.Release();"
                    elif scenario = "shared-release" then
                        "owner.Release();"
                    else
                        ""

                "u8",
                $"use pair = Pair {{ Pointer: pointer, Storage: take items }}; use owner = try Shared[Pair].Create(take pair); {transition} return pointer.Read();"
            | "replace" ->
                "u8",
                "var moved = StorageOwner { Storage: take items }; moved = StorageOwner { Storage: try OwnedArray[u8].Create(1, |index| seed) }; return pointer.Read();"
            | "conditional-replace" ->
                "u8",
                "var moved = StorageOwner { Storage: take items }; if replace { moved = StorageOwner { Storage: try OwnedArray[u8].Create(1, |index| seed) }; } return pointer.Read();"
            | "conditional-control" ->
                "u8",
                "var moved = StorageOwner { Storage: take items }; var marker = 0; if replace { marker = 1; } return pointer.Read();"
            | "return-product" -> "Pair", "return Pair { Pointer: pointer, Storage: take items };"
            | _ -> "MutPtr[u8]", "return pointer;"

        let pairAttribute, pairCleanup =
            if scenario.StartsWith("shared") then
                "@must_drop ", "@cleanup func Close(take self) { Dispose(take self.Storage); }"
            else
                "", ""

        let result =
            Helpers.parse
                $"module Std.Kernel; struct StorageOwner {{ Storage: OwnedArray[u8]; }} {pairAttribute}struct Pair {{ Pointer: MutPtr[u8]; Storage: OwnedArray[u8]; {pairCleanup} }} func Dispose(take items: OwnedArray[u8]) {{ }} func Run(replace: bool, in storage: Allocator): {resultType} fails AllocError {{ let seed: u8 = 42; var items = try OwnedArray[u8].Create(1, |index| seed); unsafe \"the transferred array owner retains its separately allocated backing\" {{ let pointer = items.StablePointer(); {finish} }} }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                (Some authority)
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        match accepted, result with
        | true, Ok ready ->
            if scenario = "move" then
                let program = Pipeline.value ready

                let owner, allocation, failure =
                    program.Functions
                    |> List.pick (fun body ->
                        body.Blocks
                        |> List.tryPick (fun block ->
                            match block.Terminator with
                            | Some(MirBoxCreate(_, _, _, _, failure, _))
                            | Some(MirSystemBoxAllocate(_, _, _, _, failure, _)) ->
                                Some(body.FunctionId, block.Id, failure)
                            | _ -> None))

                // A1 gives an allocation whose stable owner is declared again on every
                // repetition one identity per iteration, so a loop back from the success
                // path is admitted. Retrying from the failure edge repeats the allocation
                // without declaring its owner again: one owner, two generations.
                let repeatAllocation (body: MirFunction) =
                    if body.FunctionId <> owner then
                        body
                    else
                        { body with
                            Blocks =
                                body.Blocks
                                |> List.map (fun block ->
                                    if block.Id = failure then
                                        { block with
                                            Terminator = Some(MirGoto allocation) }
                                    else
                                        block) }

                match
                    Pipeline.tryAdmitCodegenReadyUnchecked
                        (fun value ->
                            { value with
                                Functions = List.map repeatAllocation value.Functions })
                        ready
                with
                | Error message ->
                    Assert.StartsWith("MIR061 repeated allocation cannot establish stable backing identity", message)
                | Ok _ -> failwith "repeated allocation site was treated as one stable generation"
        | false, Error message -> Assert.StartsWith("MIR061", message)
        | _, Ok _ -> failwith "stable backing escaped its owner"
        | _, Error message -> failwith message

    [<Fact;
      Trait("Category", "Semantics");
      HostileTestId("SEM-PROCESS-ARGUMENT-AUTHORITY");
      PrimitiveFamilyEvidence("process-arguments", "ordinary-lookalike-denial", "SEM-PROCESS-ARGUMENT-AUTHORITY")>]
    member _.``startup argument authority rejects malformed and ungranted declarations``() =
        let package = "startup_fixture"

        let grant primitive =
            Ffi.grantTrusted
                true
                package
                (Map.ofList [ Ffi.trustedFunctionKey package "Main" "Probe", primitive ])
                "fixture"
            |> Helpers.get

        let bind authority source =
            Helpers.parse ("module Main; " + source)
            |> Binding.bindPackageModule package None authority None (Helpers.semanticContext ())

        for primitive, spelling, signature, contract, malformed in
            [ TrustedProcessArgumentCount,
              "process-argument-count",
              "(): usize",
              "[pure,noalloc,nonblocking,no_panic,no_trap]",
              [ "(index: usize): usize"; "(): u32"; "[T](): usize"; "(): usize fails i32" ]
              TrustedProcessArgument,
              "process-argument",
              "(index: usize): Span[u8]",
              "[pure,noalloc,nonblocking,no_panic]",
              [ "(): Span[u8]"
                "(take index: usize): Span[u8]"
                "(index: u32): Span[u8]"
                "(index: usize): Span[u32]"
                "[T](index: usize): Span[u8]" ] ] do
            let declaration signature contract =
                $"@trusted({spelling}) export func Probe{signature} {contract};"

            let authority = grant primitive
            bind (Some authority) (declaration signature contract) |> Helpers.get |> ignore
            Assert.True(bind None (declaration signature contract) |> Result.isError)

            let other =
                if primitive = TrustedProcessArgument then
                    TrustedProcessArgumentCount
                else
                    TrustedProcessArgument

            Assert.True(bind (Some(grant other)) (declaration signature contract) |> Result.isError)

            for signature in malformed do
                match bind (Some authority) (declaration signature contract) with
                | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM306")
                | Ok _ -> failwithf "malformed startup declaration was admitted: %s" signature

            for contract in
                [ "[pure,nonblocking,no_panic]"
                  "[pure,noalloc,no_panic]"
                  "[noalloc,nonblocking,no_panic]" ] do
                Assert.True(bind (Some authority) (declaration signature contract) |> Result.isError)

        let ordinary =
            bind None "export func Count(): usize { return 0; } export func Argument(index: usize): Span[u8] { trap; }"
            |> Helpers.get

        Assert.All(ordinary.Functions, fun function' -> Assert.True(function'.CompilerPrimitive.IsNone))

    [<Theory;
      InlineData("u8");
      InlineData("u16");
      Trait("Category", "Semantics");
      Trait("Category", "HIR");
      Trait("Category", "MIR");
      HostileTestId("HIR-PROCESS-ARGUMENT-FORGERY");
      HostileTestId("MIR-PROCESS-ARGUMENT-FORGERY");
      PrimitiveFamilyEvidence("process-arguments", "hir-forgery-denial", "HIR-PROCESS-ARGUMENT-FORGERY");
      PrimitiveFamilyEvidence("process-arguments", "mir-forgery-denial", "MIR-PROCESS-ARGUMENT-FORGERY")>]
    member _.``startup argument primitives retain exact typed contracts``(element: string) =
        let context = Helpers.semanticContext ()
        let package = "startup_fixture"

        let authority =
            Ffi.grantTrusted
                true
                package
                (Map.ofList
                    [ Ffi.trustedFunctionKey package "Main" "Count", TrustedProcessArgumentCount
                      Ffi.trustedFunctionKey package "Main" "Argument", TrustedProcessArgument ])
                "fixture"
            |> Helpers.get

        let bound =
            Helpers.parse
                $"module Main; @trusted(process-argument-count) export func Count(): usize [pure,noalloc,nonblocking,no_panic,no_trap]; @trusted(process-argument) export func Argument(index: usize): Span[{element}] [pure,noalloc,nonblocking,no_panic]; func OrdinaryCount(): usize {{ return 0; }} func OrdinaryArgument(index: usize): Span[{element}] {{ trap; }} func Echo(units: Span[{element}]): Span[{element}] {{ return units; }} func Forward(index: usize): Span[{element}] {{ let units = Argument(index); return Echo(units); }} export func Main(): i32 {{ return 42; }}"
            |> Binding.bindPackageModule package None (Some authority) None context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get

        let hir = Hir.lower bound

        match Hir.verify (Helpers.builtins context) hir with
        | Ok verified ->
            Assert.Contains(
                Owned { Root = ResultRoot; Path = [] },
                RelationDescriptor.relations (Helpers.admittedRelations (Helpers.builtins context) verified "Forward")
            )

            let generic = Pipeline.lower (Helpers.builtins context) verified

            let ready =
                generic
                |> MirText.instantiate
                |> Result.bind MirText.specialize
                |> Result.bind MirText.primitive
                |> Result.bind MirText.codegenReady
                |> Helpers.get

            let builtins = Helpers.builtins context

            for target, nativeElement in
                [ { windowsTarget with
                      DataLayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128" },
                  "u16"
                  { windowsTarget with
                      Triple = "x86_64-unknown-linux-gnu"
                      LinkerKind = "clang"
                      DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128" },
                  "u8" ] do
                match Abi.plan target ready with
                | Ok _ when element = nativeElement -> ()
                | Error message when element <> nativeElement -> Assert.StartsWith("ABI013", message)
                | other -> failwithf "unexpected startup target/element admission: %A" other

            for selected in hir.Bodies |> List.filter (fun body -> body.CompilerPrimitive.IsSome) do
                let ordinary =
                    hir.Bodies
                    |> List.find (fun body ->
                        body.Name = if selected.CompilerPrimitive = Some ProcessArgumentCount then
                                        "OrdinaryCount"
                                    else
                                        "OrdinaryArgument")

                let rejectHir transform =
                    let forged =
                        { hir with
                            Bodies =
                                hir.Bodies
                                |> List.map (fun body ->
                                    if body.FunctionId = selected.FunctionId then
                                        transform body
                                    else
                                        body) }

                    match Hir.verify builtins forged with
                    | Error message -> Assert.StartsWith("HIR055", message)
                    | Ok _ -> failwith "forged startup HIR was admitted"

                rejectHir (fun body ->
                    { body with
                        OwnerTypeId = Some builtins.I32 })

                rejectHir (fun body -> { body with ResultType = builtins.U32 })
                rejectHir (fun body -> { body with NoAlloc = false })

                rejectHir (fun body ->
                    { body with
                        FailureType = Some builtins.I32 })

                rejectHir (fun body -> { body with Statements = [] })
                rejectHir (fun body -> { body with CompilerPrimitive = None })

                let forgedOperation =
                    { hir with
                        Bodies =
                            hir.Bodies
                            |> List.map (fun body ->
                                if body.FunctionId <> selected.FunctionId then
                                    body
                                else
                                    { body with
                                        Statements =
                                            body.Statements
                                            |> List.map (function
                                                | HirReturn(local,
                                                            ({ Kind = HirUnary(operation, operand) } as value),
                                                            range) ->
                                                    let operation =
                                                        match operation with
                                                        | HirProcessArgumentCount _ ->
                                                            HirProcessArgumentCount ordinary.FunctionId
                                                        | HirProcessArgument _ ->
                                                            HirProcessArgument ordinary.FunctionId
                                                        | _ -> failwith "expected startup operation"

                                                    HirReturn(
                                                        local,
                                                        { value with
                                                            Kind = HirUnary(operation, operand) },
                                                        range
                                                    )
                                                | _ -> failwith "expected startup return") }) }

                match Hir.verify builtins forgedOperation with
                | Error message -> Assert.StartsWith("HIR078", message)
                | Ok _ -> failwith "ordinary function gained startup operation authority"

                for admit in
                    [ (fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic |> Result.map ignore)
                      (fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready |> Result.map ignore) ] do
                    let checkMir code (transform: MirFunction -> MirFunction) =
                        match
                            admit (fun program ->
                                { program with
                                    Functions =
                                        program.Functions
                                        |> List.map (fun body ->
                                            if body.FunctionId = selected.FunctionId then
                                                transform body
                                            else
                                                body) })
                        with
                        | Error message -> Assert.Contains(code, message)
                        | Ok _ -> failwith "forged startup MIR was admitted"

                    let rejectMir = checkMir "MIR063"

                    rejectMir (fun body ->
                        { body with
                            OwnerTypeId = Some builtins.I32 })

                    rejectMir (fun body -> { body with ResultType = builtins.U32 })
                    rejectMir (fun body -> { body with NoAlloc = false })

                    rejectMir (fun body ->
                        { body with
                            FailureType = Some builtins.I32 })

                    rejectMir (fun body -> { body with Blocks = [] })
                    rejectMir (fun body -> { body with CompilerPrimitive = None })

                    checkMir "MIR078" (fun body ->
                        let mutable changed = 0

                        let forge (value: MirValue) =
                            match value.Kind with
                            | MirUnary(((MirProcessArgumentCount _ | MirProcessArgument _) as operation), operand) ->
                                changed <- changed + 1

                                let operation =
                                    match operation with
                                    | MirProcessArgumentCount _ -> MirProcessArgumentCount ordinary.FunctionId
                                    | _ -> MirProcessArgument ordinary.FunctionId

                                { value with
                                    Kind = MirUnary(operation, operand) }
                            | _ -> value

                        let blocks =
                            body.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Instructions =
                                        block.Instructions
                                        |> List.map (function
                                            | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                MirStoreLocal(local, forge value)
                                            | MirSnapshotLocal(local, value) -> MirSnapshotLocal(local, forge value)
                                            | instruction -> instruction)
                                    Terminator =
                                        match block.Terminator with
                                        | Some(MirReturn value) -> Some(MirReturn(forge value))
                                        | other -> other })

                        Assert.True(changed > 0)
                        { body with Blocks = blocks })
        | Error problem -> failwithf "%s: %A" problem hir.Bodies

    [<Theory;
      InlineData("values.AsPointer()");
      InlineData("values.AsPointer().Offset(offset)");
      InlineData("values.AsPointer().Offset(offset).Nullable().AssumeNonNull()");
      InlineData("values.AsPointer().Offset(offset).Reinterpret[u8]()");
      InlineData("values.AsPointer().Nullable().AssumeNonNull()");
      InlineData("values.AsPointer().Reinterpret[u8]()");
      Trait("Category", "Semantics")>]
    member _.``derived raw pointer returns retain span backing``(expression: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                $"module Main; func Pointer(values: Span[u8], offset: usize): Ptr[u8] {{ unsafe \"the returned pointer retains the input span backing\" {{ return {expression}; }} }} export func Main(): i32 {{ return 42; }}"
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let pointer =
            RelationDescriptor.relations (Helpers.admittedRelations builtins hir "Pointer")

        let result = { Root = ResultRoot; Path = [] }
        let source = { Root = ParameterRoot 0; Path = [] }
        Assert.Contains(SharedBorrow(result, [ source ]), pointer)
        Assert.Contains(BackedBy(result, [ source ]), pointer)

        hir
        |> Pipeline.lower builtins
        |> MirText.instantiate
        |> Result.bind MirText.specialize
        |> Result.bind MirText.primitive
        |> Result.bind MirText.codegenReady
        |> Helpers.get
        |> ignore

    // Raw-pointer, builtin-qualifier and finite-scalar intrinsics apply only after the
    // receiver or qualifier resolves to their owning category; the same spellings on a
    // user type, on a call result and behind a local that shadows a builtin type name
    // select the declared user members.
    [<Fact; Trait("Category", "Native")>]
    member _.``compiler-known member spellings resolve declared user members``() =
        let root =
            Helpers.tempSourcePackage
                """module Main;
struct Cell {
    Value: i32;
    func Nullable(self): i32 { return self.Value; }
    func IsNotNull(self): bool { return self.Value > 0; }
    func Reinterpret[T](self): i32 { return self.Value + 1; }
    func Truncate(self, by: i32): i32 { return self.Value - by; }
    func FromRaw(value: i32): Cell { return Cell { Value: value }; }
    func Seed(value: u32): Cell { return Cell { Value: 1 }; }
    func TryFrom(value: i32): Cell { return Cell { Value: value + 2 }; }
    func FromBitsTruncate(value: i32): Cell { return Cell { Value: value + 3 }; }
}
struct Maker { Base: i32; func FromRaw(self, value: i32, count: usize): i32 { return self.Base + value; } }
func Make(): Cell { return Cell { Value: 10 }; }
export func Main(): i32 {
    let cell = Cell { Value: 10 };
    if cell.Nullable() != 10 { return 1; }
    if Make().Nullable() != 10 { return 2; }
    if not cell.IsNotNull() or not Make().IsNotNull() { return 3; }
    if cell.Reinterpret[bool]() != 11 or Make().Reinterpret[u8]() != 11 { return 4; }
    if cell.Truncate(3) != 7 { return 5; }
    if Cell.FromRaw(4).Value != 4 { return 6; }
    if Cell.Seed(7).Value != 1 { return 7; }
    if Cell.TryFrom(1).Value != 3 { return 8; }
    if Cell.FromBitsTruncate(1).Value != 4 { return 9; }
    let Span = Maker { Base: 2 };
    return Span.FromRaw(40, 1);
}
"""

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // Raw pointers keep owning these names: wrong pointer kinds and shapes report the
    // pointer diagnostics, while a user type without the member reports ordinary lookup.
    [<Theory;
      InlineData("unsafe func Probe(pointer: NullablePtr[u8]): NullablePtr[u8] { unsafe \"probe\" { return pointer.Nullable(); } }",
                 "SEM258",
                 "Nullable requires a non-null raw pointer");
      InlineData("unsafe func Probe(pointer: Ptr[u8]): bool { unsafe \"probe\" { return pointer.IsNotNull(); } }",
                 "SEM258",
                 "IsNotNull requires a nullable raw pointer");
      InlineData("unsafe func Probe(pointer: Ptr[u8]): Ptr[u8] { unsafe \"probe\" { return pointer.Reinterpret[u8](1); } }",
                 "SEM018",
                 "function 'Reinterpret' expects no arguments");
      InlineData("unsafe func Probe(pointer: Ptr[u8]): Ptr[u8] { unsafe \"probe\" { return pointer.Reinterpret[u8, u8](); } }",
                 "SEM259",
                 "Reinterpret requires exactly one named pointee type");
      InlineData("unsafe func Probe(pointer: Out[i32]): MutPtr[i32] { unsafe \"probe\" { return pointer.Reinterpret[i32](); } }",
                 "SEM258",
                 "initialization-state pointers cannot be reinterpreted");
      InlineData("struct Plain { Value: i32; } func Probe(value: Plain): i32 { return value.Nullable(); }",
                 "SEM105",
                 "type has no constrained interface method 'Nullable'");
      InlineData("struct Plain { Value: i32; } func Probe(value: Plain): bool { return value.IsNotNull(); }",
                 "SEM105",
                 "type has no constrained interface method 'IsNotNull'");
      InlineData("struct Plain { Value: i32; } func Probe(value: Plain): i32 { return value.Reinterpret[u8](); }",
                 "SEM105",
                 "type has no constrained interface method 'Reinterpret'");
      Trait("Category", "Semantics")>]
    member _.``raw pointer member names dispatch on the resolved receiver``
        (declaration: string, id: string, message: string)
        =
        match
            $"module Raw; {declaration}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics ->
            Assert.Equal<(string * string) list>(
                [ id, message ],
                diagnostics |> List.map (fun diagnostic -> diagnostic.Id, diagnostic.Message)
            )
        | Ok _ -> Assert.Fail "expected member rejection"

    [<Fact;
      HostileTestId("FFI-C-IDENTITY-EXACT");
      PrimitiveFamilyEvidence("ffi-types", "ordinary-lookalike-denial", "FFI-C-IDENTITY-EXACT")>]
    member _.``C scalar identity and pointer family bind as compiler-owned types``() =
        let context = Helpers.semanticContext ()

        let source =
            "@link(kernel32) module Main; export extern unsafe func Beep(frequency: C.UInt, duration: C.UInt): C.Bool; export func Main(): i32 { return 0; }"

        let program = source |> Helpers.parse |> bindFfiModule context |> Helpers.get

        let external = Assert.Single program.ImportedFunctions
        let builtins = SemanticContext.builtins context
        Assert.Equal("Beep", external.LinkName)
        Assert.True([ builtins.CUInt; builtins.CUInt ] = external.ParameterTypes)
        Assert.Equal(builtins.CBool, external.ResultType)
        Assert.Equal<Set<EffectDomain>>(Set.singleton EffectDomain.Ffi, external.Effects)
        Assert.Equal(BlockingUnknown, external.Blocking)

        let lookalike =
            "@link(kernel32) module Main; struct UInt { Value: u32; } export extern unsafe func Beep(frequency: UInt): i32; export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> bindFfiModule (Helpers.semanticContext ())

        Assert.True(Result.isError lookalike)

        let ffiIdentities =
            [ CVoid
              CChar
              CSChar
              CUChar
              CShort
              CUShort
              CInt
              CUInt
              CLong
              CULong
              CLongLong
              CULongLong
              CSize
              CSSize
              CFloat
              CDouble
              CWChar
              CBool
              Ptr
              MutPtr
              NullablePtr
              NullableMutPtr
              Out
              OutPtr
              Uninit ]

        for identity in ffiIdentities do
            let spelling = BuiltinTypeIdentity.name identity

            let source =
                if identity = CVoid then
                    $"@link(test) module Main; export extern unsafe func Probe(): {spelling}; export func Main(): i32 {{ return 0; }}"
                else
                    let typeName =
                        if BuiltinTypeIdentity.arity identity = 0 then
                            spelling
                        else
                            $"{spelling}[i32]"

                    $"@link(test) module Main; export extern unsafe func Probe(value: {typeName}): i32; export func Main(): i32 {{ return 0; }}"

            source
            |> Helpers.parse
            |> bindFfiModule (Helpers.semanticContext ())
            |> Helpers.get
            |> ignore

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); HostileTestId("FFI-PHASE-FORGERY")>]
    member _.``authenticated FFI signature identity cannot be changed after binding``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            "@link(kernel32) module Main; export extern unsafe func Beep(frequency: C.UInt): C.Bool; export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let forgedHir =
            { hir with
                ImportedFunctions =
                    hir.ImportedFunctions
                    |> List.map (fun imported ->
                        if imported.Ffi.IsSome then
                            { imported with
                                ParameterTypes = [ builtins.U32 ] }
                        else
                            imported) }

        match Hir.verify builtins forgedHir with
        | Error message -> Assert.StartsWith("HIR055", message)
        | Ok _ -> failwith "forged FFI signature reached verified HIR"

        match Hir.extendPrimitiveAuthority forgedHir with
        | Error message -> Assert.StartsWith("HIR055", message)
        | Ok _ -> failwith "forged FFI signature re-minted HIR authority"

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match
            generic
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
                { body with
                    ImportedFunctions =
                        body.ImportedFunctions
                        |> List.map (fun imported ->
                            if imported.Ffi.IsSome then
                                { imported with
                                    ParameterTypes = [ builtins.U32 ] }
                            else
                                imported) })
        with
        | Error message -> Assert.Contains("MIR063", message)
        | Ok _ -> failwith "forged FFI signature reached verified MIR"

    [<Fact>]
    member _.``C declarations carry exact Ffi and Blocking classifications``() =
        let context = Helpers.semanticContext ()

        let program =
            "@link(test) module Main; export extern unsafe func Wait(): C.Int [Blocking]; export extern unsafe func Poll(): C.Int [nonblocking]; export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Helpers.get

        let function' name =
            program.ImportedFunctions |> List.find (_.Name >> (=) name)

        for name, blocking in [ "Wait", BlockingPolicy.Blocking; "Poll", BlockingPolicy.NonBlocking ] do
            let actual = function' name
            Assert.Equal<Set<EffectDomain>>(Set.singleton EffectDomain.Ffi, actual.Effects)
            Assert.Equal(blocking, actual.Blocking)
            Assert.Equal(blocking, actual.Ffi.Value.Blocking)

    [<Fact>]
    member _.``Raw FFI cannot be self-granted by source``() =
        let result =
            "@link(kernel32) module Main; export extern unsafe func Beep(frequency: C.UInt, duration: C.UInt): C.Bool; export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM236")
        | Ok _ -> Assert.Fail("expected RawFfi authority rejection")

    [<Fact>]
    member _.``Raw C calls use the ordinary HIR MIR ABI and LLVM path``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let source =
            "@link(test) module Main; export extern unsafe func answer(): i32; export func Main(): i32 { unsafe \"C declaration and linked definition agree\" { return answer(); } }"

        let program =
            source
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        Assert.Equal(2, program.Module.UnsafeOperations.Length)

        for operation in program.Module.UnsafeOperations do
            Assert.Contains(operation.Category, [ UnsafeCall; FfiCall ])
            Assert.Equal("C declaration and linked definition agree", operation.Reason)

        let codegen =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get

        Assert.Single((Pipeline.value codegen.Mir).ImportedFunctions) |> ignore
        let foreign = Assert.Single codegen.Abi.ForeignFunctions
        Assert.Equal(Some "test", foreign.NativeDependency)
        Assert.Equal(CAbiDirect [ "integer" ], foreign.Return.Passing)

        Assert.NotEmpty(
            NativeObjects.entries
                (Backend.emitInspectedObject
                    Buk.Base.WorkerBudget.shared
                    1
                    None
                    System.Threading.CancellationToken.None
                    codegen
                 |> Helpers.get)
                    .Objects
        )

    [<Fact>]
    member _.``Windows C layouts keep long wchar and size identities exact``() =
        Assert.Equal(Ok { CSize = 4; CAlignment = 4 }, Ffi.scalarLayout windowsTarget CScalar.CLong)
        Assert.Equal(Ok { CSize = 2; CAlignment = 2 }, Ffi.scalarLayout windowsTarget CScalar.CWChar)
        Assert.Equal(Ok { CSize = 8; CAlignment = 8 }, Ffi.scalarLayout windowsTarget CScalar.CSize)

        Assert.Equal(
            Ok
                { Layout = { CSize = 8; CAlignment = 8 }
                  Passing = CAbiDirect [ "floating" ]
                  Convention = C },
            Ffi.classify windowsTarget C (CScalarValue CScalar.CDouble)
        )

        let triple =
            CStructValue(
                "Triple",
                CRepresentation,
                [ "x", CScalarValue CScalar.CInt
                  "y", CScalarValue CScalar.CInt
                  "z", CScalarValue CScalar.CInt ]
            )

        Assert.Equal(CAbiIndirect 4, (Ffi.classify windowsTarget C triple |> Helpers.get).Passing)

        let sysvTarget =
            { windowsTarget with
                Triple = "x86_64-unknown-linux-gnu" }

        Assert.Equal(CAbiDirect [ "integer"; "integer" ], (Ffi.classify sysvTarget C triple |> Helpers.get).Passing)

        let callback =
            CFunctionPointerValue(
                C,
                [ CPointerValue(ReadPointer, CScalarValue CScalar.CVoid) ],
                CScalarValue CScalar.CInt
            )

        Assert.Equal(CAbiDirect [ "integer" ], (Ffi.classify windowsTarget C callback |> Helpers.get).Passing)

    [<Fact>]
    member _.``Codegen C aggregate layout follows the selected target``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; @repr(C) struct NativeScalars { Long: C.ULong; Wide: C.WChar; } export func Main(): i32 { return 42; }"

        let definition =
            (Pipeline.value ready).Types
            |> List.find (fun type' -> type'.Name = "NativeScalars")

        let planned target =
            (Abi.plan target ready |> Helpers.get).Layout.Types
            |> List.find (fun type' -> type'.TypeId = definition.TypeId)

        let windows =
            planned
                { windowsTarget with
                    DataLayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128" }

        let linux =
            planned
                { Triple = "x86_64-unknown-linux-gnu"
                  DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
                  LinkerKind = "clang" }

        Assert.Equal((8, 4), (windows.Size, windows.Alignment))
        Assert.Equal<int list>([ 0; 4 ], windows.Fields |> List.map _.Offset)
        Assert.Equal((16, 8), (linux.Size, linux.Alignment))
        Assert.Equal<int list>([ 0; 8 ], linux.Fields |> List.map _.Offset)

    [<Fact>]
    member _.``Calling conventions are closed and WinApi survives binding``() =
        let accepted =
            "@link(kernel32) module Raw; @callconv(.WinApi) export extern unsafe func GetCurrentProcessId(): C.UInt;"
            |> Helpers.parse
            |> bindFfiModule (Helpers.semanticContext ())
            |> Helpers.get

        Assert.Equal(WinApi, accepted.ImportedFunctions.Head.Ffi.Value.Convention)

        let rejected =
            "@link(test) module Raw; @callconv(.invented) export extern unsafe func call(): C.Int;"
            |> Helpers.parse
            |> bindFfiModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM249")
        | Ok _ -> Assert.Fail("expected unknown calling convention rejection")

    [<Fact>]
    member _.``Out values fail closed until initialized and can be taken once``() =
        let empty = Ffi.emptyOut<int>
        Assert.Equal(Error "FFI015 cannot read an uninitialized out value", Ffi.takeOut empty)

        let initialized = Ffi.initializeOut 42 empty |> Helpers.get
        let value, taken = Ffi.takeOut initialized |> Helpers.get
        Assert.Equal(42, value)
        Assert.Equal(Error "FFI016 out value was already taken", Ffi.takeOut taken)

    [<Fact>]
    member _.``Raw pointer operations require reasons and lower through LLVM``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let source =
            "module Main; export unsafe func Read(pointer: Ptr[i32]): i32 [noalloc, no_panic, no_trap] { unsafe \"caller proves one readable aligned element\" { return pointer.Read(); } } export func Main(): i32 { return 0; }"

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let operation = Assert.Single program.Module.UnsafeOperations
        Assert.Equal(RawPointerDeref, operation.Category)
        Assert.Equal("caller proves one readable aligned element", operation.Reason)

        let llvm =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None
            |> Helpers.get

        Assert.Contains("raw_pointer_read", llvm)

        let rejected =
            "module Raw; export unsafe func Read(pointer: Ptr[i32]): i32 { return pointer.Read(); }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM257")
        | Ok _ -> Assert.Fail("expected reasoned unsafe rejection")

    [<Fact>]
    member _.``Span raw extraction is reasoned and keeps its backing loan``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "module Main; unsafe func First(values: Span[u8]): u8 [noalloc, no_panic, no_trap] { unsafe \"span stays live for the immediate pointer read\" { let pointer = values.AsPointer(); return pointer.Read(); } } unsafe func Second(values: Span[u8]): u8 [noalloc, no_panic, no_trap] { unsafe \"checked offset keeps the same span provenance\" { let pointer = values.AsPointer(); let offset = pointer.Offset(1); return offset.Read(); } } unsafe func Recast(pointer: Ptr[u8]): Ptr[C.Char] [noalloc, no_panic, no_trap] { unsafe \"C API consumes the same byte address as char\" { return pointer.Reinterpret[C.Char](); } } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        Assert.Contains(program.Module.UnsafeOperations, fun operation -> operation.Category = PointerReinterpret)

        let llvm =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None
            |> Helpers.get

        Assert.Contains("span_address", llvm)

        let stateBypass =
            "module Raw; unsafe func Bad(output: Out[i32]): MutPtr[i32] { unsafe \"attempted state bypass\" { return output.Reinterpret[i32](); } }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match stateBypass with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM258")
        | Ok _ -> Assert.Fail("expected initialization-state reinterpretation rejection")

        let rejected =
            "module Raw; unsafe func Leak(values: Span[u8]): Ptr[u8] { return values.AsPointer(); }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM257")
        | Ok _ -> Assert.Fail("expected raw extraction reason")

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "FFI")>]
    member _.``Raw reconstruction proof evidence is isolated to its semantic operation site``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let hir =
            "module Main; unsafe func Rebuild(first: Ptr[i32], second: Ptr[i32]): i32 { unsafe \"the caller proves both pointers each name one initialized aligned readable element\" { let firstValue = View.FromRaw(first); let secondValue = View.FromRaw(second); return firstValue + secondValue; } } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let rec reconstructionEvidence statements =
            statements
            |> List.collect (function
                | HirLocalDeclaration(_, _, { Kind = HirUnary(HirViewFromRaw evidence, _) }, _) -> [ evidence ]
                | HirIf(_, yes, no, _) -> reconstructionEvidence yes @ reconstructionEvidence no
                | HirWhile(_, body, _)
                | HirLoop(body, _)
                | HirAwaitFor(body, _)
                | HirBlock(body, _) -> reconstructionEvidence body
                | _ -> [])

        let evidence =
            hir.Bodies
            |> List.find (fun body -> body.Name = "Rebuild")
            |> _.Statements
            |> reconstructionEvidence

        let first, second = evidence[0], evidence[1]

        let forgeHir replacement =
            let mutable ordinal = 0

            let rec statements values =
                values
                |> List.map (function
                    | HirLocalDeclaration(local,
                                          mutable',
                                          ({ Kind = HirUnary(HirViewFromRaw current, operand) } as value),
                                          origin) ->
                        ordinal <- ordinal + 1

                        if ordinal = 2 then
                            HirLocalDeclaration(
                                local,
                                mutable',
                                { value with
                                    Kind = HirUnary(HirViewFromRaw(replacement current), operand) },
                                origin
                            )
                        else
                            HirLocalDeclaration(local, mutable', value, origin)
                    | HirIf(condition, yes, no, origin) -> HirIf(condition, statements yes, statements no, origin)
                    | HirWhile(condition, body, origin) -> HirWhile(condition, statements body, origin)
                    | HirLoop(body, origin) -> HirLoop(statements body, origin)
                    | HirAwaitFor(body, origin) -> HirAwaitFor(statements body, origin)
                    | HirBlock(body, origin) -> HirBlock(statements body, origin)
                    | statement -> statement)

            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.Name = "Rebuild" then
                            { body with
                                Statements = statements body.Statements }
                        else
                            body) }

        let rejectsHir replacement =
            match forgeHir replacement |> Hir.verify builtins with
            | Error problem -> Assert.Contains("HIR083", problem)
            | Ok _ -> Assert.Fail("raw reconstruction evidence crossed semantic operation sites")

        rejectsHir (fun current -> { current with Site = first.Site })

        rejectsHir (fun current ->
            { current with
                AssertedProofClasses = Set.singleton ProvenanceProof })

        rejectsHir (fun current ->
            { current with
                AssertedProofClasses = Set.singleton ExtentProof })

        let secondRange = UnsafeSiteId.range second.Site

        rejectsHir (fun current ->
            { current with
                Site =
                    UnsafeSiteId.create
                        (UnsafeSiteId.moduleName current.Site)
                        (UnsafeSiteId.declarationName current.Site)
                        (UnsafeSiteId.category current.Site)
                        { secondRange with
                            Start = secondRange.Start + 1 } })

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let forgeMir (body: UncheckedMir) =
            let mutable ordinal = 0

            let rewrite (value: MirValue) =
                match value.Kind with
                | MirUnary(MirViewFromRaw _, operand) ->
                    ordinal <- ordinal + 1

                    if ordinal = 2 then
                        { value with
                            Kind = MirUnary(MirViewFromRaw first, operand) }
                    else
                        value
                | _ -> value

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                    MirStoreLocal(local, rewrite value)
                                                | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic with
        | Error problem -> Assert.Contains("unsafe", problem)
        | Ok _ -> Assert.Fail("MIR raw reconstruction evidence crossed semantic operation sites")

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "FFI")>]
    member _.``Raw view reconstruction preserves authenticated provenance only``() =
        let compile source =
            let context = Helpers.semanticContext ()
            let builtins = SemanticContext.builtins context

            let generic =
                source
                |> Helpers.parse
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins
                |> Helpers.get
                |> Pipeline.lower builtins

            generic
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        "module Main; func Rebuild(values: Span[i32]): usize [noalloc, no_panic, no_trap] { unsafe \"the pointer and exact count come from this live span\" { let pointer = values.AsPointer(); let rebuilt = Span.FromRaw(pointer, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
        |> compile
        |> Helpers.get
        |> ignore

        "module Main; func Rebuild(values: Span[i32]): usize [noalloc, no_panic, no_trap] { unsafe \"zero offset preserves this span's exact extent\" { let pointer = values.AsPointer(); let offset = pointer.Offset(0); let rebuilt = Span.FromRaw(offset, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
        |> compile
        |> Helpers.get
        |> ignore

        "module Main; struct Holder { Pointer: Ptr[i32]; } func Rebuild(values: Span[i32]): usize [noalloc, no_panic, no_trap] { unsafe \"the raw field carries the pointer's authenticated lineage\" { let pointer = values.AsPointer(); let holder = Holder { Pointer: pointer }; let rebuilt = Span.FromRaw(holder.Pointer, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
        |> compile
        |> Helpers.get
        |> ignore

        "module Main; func Rebuild(values: Span[u8]): usize [noalloc, no_panic, no_trap] { unsafe \"byte and C char share the asserted representation and lineage\" { let pointer = values.AsPointer(); let characters = pointer.Reinterpret[C.Char](); let rebuilt = Span.FromRaw(characters, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
        |> compile
        |> Helpers.get
        |> ignore

        "module Main; func Rebuild(values: Span[i32]): usize [noalloc, no_panic, no_trap] { unsafe \"a more-aligned element proves byte alignment conservatively\" { let bytes = values.AsPointer().Reinterpret[u8](); let rebuilt = Span.FromRaw(bytes, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
        |> compile
        |> Helpers.get
        |> ignore

        let compileTreaty source =
            let context = Helpers.semanticContext ()
            let builtins = SemanticContext.builtins context

            let bound = source |> Helpers.parse |> bindFfiModule context |> Helpers.get

            let imports =
                bound.ImportedFunctions
                |> List.map (fun imported ->
                    let target = { Root = ResultRoot; Path = [] }

                    let source = { Root = ParameterRoot 0; Path = [] }

                    { imported with
                        Ffi =
                            imported.Ffi
                            |> Option.map (fun ffi ->
                                { ffi with
                                    TreatyIdentity = Some "sha256:treaty"
                                    ResultProvenance =
                                        Some
                                            { BackingParameter = 0
                                              LengthParameter = 1 } })
                        Relations =
                            RelationDescriptor.create
                                [ SharedBorrow(target, [ source ]); BackedBy(target, [ source ]) ]
                            |> Helpers.get })

            let generic =
                { bound with
                    ImportedFunctions = imports }
                |> EntryPoint.validateExecutable builtins
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins
                |> Helpers.get
                |> Pipeline.lower builtins

            generic
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        "@link(test) module Main; export extern unsafe func identity(pointer: Ptr[i32], count: C.Size): Ptr[i32]; func Rebuild(values: Span[i32]): usize { unsafe \"the treaty preserves the proven buffer argument and its bounded extent\" { let pointer = identity(values.AsPointer(), C.Size.From(values.Count())); let rebuilt = Span.FromRaw(pointer, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
        |> compileTreaty
        |> Helpers.get
        |> ignore

        match
            "@link(test) module Main; export extern unsafe func identity(pointer: Ptr[i32], count: C.Size): Ptr[i32]; func Bad(pointer: Ptr[i32], count: usize): usize { unsafe \"a treaty cannot originate lineage for an unproven argument\" { let returned = identity(pointer, C.Size.From(count)); let rebuilt = Span.FromRaw(returned, count); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
            |> compileTreaty
        with
        | Error message -> Assert.Contains("MIR083 raw reconstruction is missing provenance", message)
        | Ok _ -> Assert.Fail("treaty boundary minted provenance")

        match
            "@link(test) module Main; export extern unsafe func identity(pointer: Ptr[u8], count: C.Size): Ptr[i32]; func Bad(values: Span[u8]): i32 { unsafe \"a treaty preserves lineage but cannot invent stronger result alignment\" { let returned = identity(values.AsPointer(), C.Size.From(values.Count())); return View.FromRaw(returned); } } export func Main(): i32 { return 0; }"
            |> compileTreaty
        with
        | Error message -> Assert.Contains("MIR083 raw reconstruction is missing alignment", message)
        | Ok _ -> Assert.Fail("treaty boundary invented result alignment")

        "module Main; unsafe func Read(pointer: Ptr[i32]): i32 [noalloc, no_panic, no_trap] { unsafe \"the caller proves one initialized aligned readable element\" { let value = View.FromRaw(pointer); return value; } } export func Main(): i32 { return 0; }"
        |> compile
        |> Helpers.get
        |> ignore

        match
            "module Main; func Bad(pointer: Ptr[i32]): i32 [noalloc, no_panic, no_trap] { unsafe \"a reason cannot mint pointer provenance\" { let value = View.FromRaw(pointer); return value; } } export func Main(): i32 { return 0; }"
            |> compile
        with
        | Error message -> Assert.Contains("MIR083 raw reconstruction is missing provenance", message)
        | Ok _ -> Assert.Fail("safe raw pointer parameter minted provenance")

        match
            "module Main; func Identity(pointer: Ptr[i32]): Ptr[i32] { return pointer; } func Bad(values: Span[i32]): usize { unsafe \"an opaque call must not preserve local lineage\" { let pointer = Identity(values.AsPointer()); let rebuilt = Span.FromRaw(pointer, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
            |> compile
        with
        | Error message -> Assert.Contains("MIR083 raw reconstruction is missing provenance", message)
        | Ok _ -> Assert.Fail("opaque call preserved pointer provenance")

        match
            "module Main; func Bad(values: Span[i32]): usize { unsafe \"the requested extent exceeds the authenticated span\" { let pointer = values.AsPointer(); let rebuilt = Span.FromRaw(pointer, values.Count() + 1); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
            |> compile
        with
        | Error message -> Assert.Contains("MIR083 raw reconstruction is missing extent", message)
        | Ok _ -> Assert.Fail("raw reconstruction enlarged its authenticated extent")

        match
            "module Main; func Bad(first: Span[i32], second: Span[i32]): usize { var current = first; unsafe \"replacing the backing span invalidates the earlier address\" { let pointer = current.AsPointer(); current = second; let rebuilt = Span.FromRaw(pointer, first.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }"
            |> compile
        with
        | Error message -> Assert.Contains("MIR083 raw reconstruction is missing provenance", message)
        | Ok _ -> Assert.Fail("backing replacement preserved stale provenance")

        match
            "module Main; func Bad(values: Span[u8]): i32 { unsafe \"byte storage does not prove i32 alignment\" { let pointer = values.AsPointer().Reinterpret[i32](); return View.FromRaw(pointer); } } export func Main(): i32 { return 0; }"
            |> compile
        with
        | Error message -> Assert.Contains("MIR083 raw reconstruction is missing alignment", message)
        | Ok _ -> Assert.Fail("reinterpretation invented alignment")

        match
            "module Main; func Bad(pointer: Ptr[i32]): MutView[i32] { unsafe \"read authority cannot become change authority\" { return MutView.FromRaw(pointer); } } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM312")
        | Ok _ -> Assert.Fail("read pointer became a mutable view")

        let context = Helpers.semanticContext ()

        let program =
            "module Main; export func Main(): i32 { unsafe \"the pointer and exact count come from this live span\" { let values = [40, 2]; let span = values.AsSpan(); let pointer = span.AsPointer(); let rebuilt = Span.FromRaw(pointer, span.Count()); rebuilt.Count(); return 42; } }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (SemanticContext.builtins context))
            |> Helpers.get

        Assert.Contains(program.Module.UnsafeOperations, fun operation -> operation.Category = RawViewReconstruction)

        let root =
            Helpers.tempSourcePackage
                "module Main; export func Main(): i32 { unsafe \"the rebuilt span retains its exact two-element extent\" { let values = [40, 2]; let span = values.AsSpan(); let pointer = span.AsPointer(); let rebuilt = Span.FromRaw(pointer, span.Count()); if rebuilt.Count() == 2 { return 42; } return 0; } }"

        try
            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            Directory.Delete(root, true)

    [<Fact>]
    member _.``Out storage is explicit and taking it consumes the state``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "module Main; export unsafe func ReadOutput(): i32 [noalloc, no_panic, no_trap] { let output = Out[i32].Create(); unsafe \"foreign call initialized output\" { return output.Take(); } } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let operation = Assert.Single program.Module.UnsafeOperations
        Assert.Equal(OutPointerTake, operation.Category)

        let llvm =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None
            |> Helpers.get

        Assert.Contains("uninitialized_storage", llvm)

        let doubleTake =
            "module Raw; export unsafe func Bad(): i32 { let output = Out[i32].Create(); unsafe \"claimed initialized\" { let first = output.Take(); return output.Take(); } }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match doubleTake with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Ok _ -> Assert.Fail("expected consumed Out state rejection")

    [<Fact>]
    member _.``Treaty verification names missing safety facts``() =
        let treaty =
            { SchemaVersion = "buk.ffi-treaty.v1"
              Symbol = "read"
              Target = None
              Facts = [] }

        Assert.Equal(
            Error [ "NeedsResultOwnership"; "NeedsBlocking" ],
            Ffi.verifyTreaty [ NeedsResultOwnership; NeedsBlocking ] treaty
        )

    [<Fact>]
    member _.``CAbiSafe requires explicit recursive representation``() =
        let context = Helpers.semanticContext ()

        let accepted =
            "@link(test) module Raw; @repr(C) export struct Point { X: C.Int; Y: C.Int; } export extern unsafe func use_point(value: Point): C.Int;"
            |> Helpers.parse
            |> bindFfiModule context

        Assert.True(Result.isOk accepted)

        let rejected =
            "@link(test) module Raw; export struct Point { X: C.Int; } export extern unsafe func use_point(value: Point): C.Int;"
            |> Helpers.parse
            |> bindFfiModule (Helpers.semanticContext ())

        match rejected with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM247")
        | Ok _ -> Assert.Fail("expected default Buk representation rejection")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("1", 1)>]
    [<InlineData("PackingBytes", 4)>]
    [<InlineData("(PackingBytes / Half)", 2)>]
    [<InlineData("Policy.PackingBytes", 8)>]
    member _.``C packing normalizes ordinary typed constant expressions``(operand: string, expected: int) =
        let program =
            $"module Raw; @repr(C, packed: {operand}) export struct Packed {{ Tag: u8; Value: i32; }} const PackingBytes: usize = 4; const Half: usize = 2; struct Policy {{ const PackingBytes: usize = 8; }}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        let packed =
            program.Types |> List.find (fun definition -> definition.Name = "Packed")

        Assert.Equal(Some(PackedCRepresentation expected), packed.Representation)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("", "0", "SEM242")>]
    [<InlineData("", "3", "SEM242")>]
    [<InlineData("", "2147483648", "SEM242")>]
    [<InlineData("", "0 - 1", "SEM323")>]
    [<InlineData("", "18446744073709551615 + 1", "SEM323")>]
    [<InlineData("const Bytes: i32 = 4;", "Bytes", "SEM327")>]
    [<InlineData("const Bytes: bool = true;", "Bytes", "SEM327")>]
    [<InlineData("const Bytes: usize = Other; const Other: usize = Bytes;", "Bytes", "SEM325")>]
    [<InlineData("", "Missing", "SEM015")>]
    member _.``C packing preserves constant failures and layout bounds``
        (declarations: string, operand: string, expected: string)
        =
        let result =
            $"module Raw; {declarations} @repr(C, packed: {operand}) struct Packed {{ Tag: u8; Value: i32; }}"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | Ok _ -> Assert.Fail("invalid packing constant was admitted")

    [<Fact>]
    member _.``Raw represented union requires unsafe declaration``() =
        let result =
            "module Raw; @repr(C) export union Number { Integer(C.LongLong), Real(C.Double) }"
            |> Helpers.parse
            |> Binding.bindModule (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM245")
        | Ok _ -> Assert.Fail("expected raw union unsafe requirement")

    [<Fact>]
    member _.``Clang bindgen emits deterministic ordinary Buk and authenticated receipt``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-bindgen-" + System.Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let output = Path.Combine(root, "Basic.buk")
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let header = Path.Combine(repository, "tests", "fixtures", "ffi", "basic.h")

        FfiBindgen.generate header "Basic.Raw" "basic" output |> Helpers.get |> ignore
        let source = File.ReadAllText output
        Assert.Contains("point: NullablePtr[Point]", source)
        Assert.Contains("values: NullablePtr[C.Int]", source)

        let program =
            source
            |> Helpers.parse
            |> bindFfiModule (Helpers.semanticContext ())
            |> Helpers.get

        Assert.Equal(
            2,
            program.Types
            |> List.filter (fun type' -> type'.Representation.IsSome)
            |> List.length
        )

        Assert.Equal(2, program.ImportedFunctions.Length)
        Assert.True(File.Exists(output + ".receipt.json"))

    [<Fact>]
    member _.``Clang bindgen fails closed on variadic declarations``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-bindgen-variadic-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let header = Path.Combine(root, "variadic.h")
        let output = Path.Combine(root, "Variadic.buk")
        File.WriteAllText(header, "int log_values(const char *format, ...);")

        match FfiBindgen.generate header "Variadic.Raw" "variadic" output with
        | Error message -> Assert.Contains("variadic", message)
        | Ok _ -> Assert.Fail("expected unsupported variadic rejection")

    [<Fact>]
    member _.``Clang bindgen preserves enum constants packing and size identity``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-bindgen-enum-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let header = Path.Combine(repository, "tests", "fixtures", "ffi", "enum-packed.h")
        let output = Path.Combine(root, "EnumPacked.buk")

        FfiBindgen.generate header "EnumPacked.Raw" "enum-packed" output
        |> Helpers.get
        |> ignore

        let source = File.ReadAllText output
        Assert.Contains("export func MODE_FAST(): Mode", source)
        Assert.Contains("Value: -1", source)
        Assert.Contains("@repr(C, packed: 1) export struct PackedPair", source)
        Assert.Contains("count: C.Size", source)
        Assert.Contains("values: Ptr[PackedPair]", source)

        source
        |> Helpers.parse
        |> bindFfiModule (Helpers.semanticContext ())
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``C export owns its native symbol and header comes from semantic truth``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "module Main; @export(.C) export func Identity(value: C.Int): C.Int [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let header = FfiHeader.generate program.Module |> Helpers.get
        Assert.Contains("int Identity(int value);", header)

        let llvm =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.render Buk.Base.WorkerBudget.shared 1 System.Threading.CancellationToken.None
            |> Helpers.get

        Assert.Contains("@Identity", llvm)

        let panicContext = Helpers.semanticContext ()
        let panicBuiltins = SemanticContext.builtins panicContext

        let panicking =
            "module Main; @export(.C) export func Identity(value: i32): i32 [noalloc, no_panic, no_trap] { return value; } func Add(left: i32, right: i32): i32 { return left + right; } export func Main(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule panicContext
            |> Result.bind (EntryPoint.validateExecutable panicBuiltins)
            |> Helpers.get

        let add =
            panicking.Module.Functions
            |> List.find (fun function' -> function'.Name = "Add")
            |> _.FunctionId

        let result =
            { panicking with
                Module =
                    { panicking.Module with
                        CExports = [ add, "Add" ] } }
            |> Hir.lower
            |> Hir.verify panicBuiltins
            |> Result.map (Pipeline.lower panicBuiltins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Result.bind (Abi.plan (Target.admittedHost () |> Helpers.get))

        match result with
        | Error message -> Assert.Contains("ABI015", message)
        | Ok _ -> Assert.Fail("expected panicking C export rejection")

        // A C export copies by-value arguments, so it cannot lend a Look parameter to its
        // result; source rejects such signatures earlier, and the ABI plan fails closed.
        let lendingContext = Helpers.semanticContext ()
        let lendingBuiltins = SemanticContext.builtins lendingContext

        let lending =
            "module Main; @export(.C) export func Identity(value: i32): i32 [noalloc, no_panic, no_trap] { return value; } struct Pair { Left: i32; Right: i32; } func First(pair: Pair): View[i32] { return pair.Left; } export func Main(): i32 { let pair = Pair { Left: 0, Right: 1 }; return First(pair); }"
            |> Helpers.parse
            |> Binding.bindModule lendingContext
            |> Result.bind (EntryPoint.validateExecutable lendingBuiltins)
            |> Helpers.get

        let first =
            lending.Module.Functions
            |> List.find (fun function' -> function'.Name = "First")
            |> _.FunctionId

        let lendingResult =
            { lending with
                Module =
                    { lending.Module with
                        CExports = [ first, "First" ] } }
            |> Hir.lower
            |> Hir.verify lendingBuiltins
            |> Result.map (Pipeline.lower lendingBuiltins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Result.bind (Abi.plan (Target.admittedHost () |> Helpers.get))

        match lendingResult with
        | Error message -> Assert.Contains("ABI017", message)
        | Ok _ -> Assert.Fail("expected lending C export rejection")

    [<Fact>]
    member _.``Treaty parser verifies raw shape target authority and evidence``() =
        let treaty =
            """{"schemaVersion":"buk.ffi-treaty.v1","symbol":"read","target":"x86_64-pc-windows-msvc","facts":[{"kind":"parameter-nullability","parameter":0,"value":"nonnull","evidence":{"kind":"header","anchor":"native.sqlite","authority":"clang-20","identity":"sha256:abc"}},{"kind":"blocking","value":"nonblocking","evidence":{"kind":"docs","anchor":"native.sqlite","authority":"review","identity":"sha256:def"}}]}"""
            |> TreatyVerifier.parse
            |> Helpers.get

        let raw =
            { Symbol = "read"
              Target = "x86_64-pc-windows-msvc"
              NativeDependency = "native.sqlite"
              ParameterCount = 1
              PointerParameters = Set.singleton 0
              LengthParameters = Set.empty
              OutParameters = Set.empty
              CallbackParameters = Set.empty
              ReturnsPointer = false
              RawFfiAuthenticated = true
              EvidenceIdentities = Set.ofList [ "sha256:abc"; "sha256:def" ] }

        Assert.True(
            TreatyVerifier.verify raw [ NeedsParameterNullability 0; NeedsBlocking ] treaty
            |> Result.isOk
        )

        let adapter = TreatyVerifier.planSafeAdapter raw treaty |> Helpers.get
        Assert.Equal(NonBlocking, adapter.Blocking)
        Assert.Equal("native.sqlite", adapter.NativeDependency)

        let hostile =
            { raw with
                PointerParameters = Set.empty }

        match TreatyVerifier.verify hostile [ NeedsParameterNullability 0 ] treaty with
        | Error errors -> Assert.Contains(errors, fun error -> error.Contains("raw pointer parameter"))
        | Ok _ -> Assert.Fail("treaty invented pointer nullability")

        let forgedEvidence =
            { treaty with
                Facts =
                    treaty.Facts
                    |> List.map (fun fact ->
                        { fact with
                            Evidence =
                                { fact.Evidence with
                                    Identity = "sha256:forged" } }) }

        match TreatyVerifier.verify raw [] forgedEvidence with
        | Error errors -> Assert.Contains(errors, fun error -> error.Contains("not authenticated"))
        | Ok _ -> Assert.Fail("treaty invented evidence authority")

        let resultTreaty =
            """{"schemaVersion":"buk.ffi-treaty.v1","symbol":"slice","target":"x86_64-pc-windows-msvc","facts":[{"kind":"parameter-nullability","parameter":0,"value":"nonnull","evidence":{"kind":"header","anchor":"native.slice","authority":"clang","identity":"sha256:slice"}},{"kind":"result-nullability","value":"nonnull","evidence":{"kind":"header","anchor":"native.slice","authority":"clang","identity":"sha256:slice"}},{"kind":"result-ownership","value":"borrowed","evidence":{"kind":"header","anchor":"native.slice","authority":"clang","identity":"sha256:slice"}},{"kind":"borrowed-backing","value":"buffer","evidence":{"kind":"treaty","anchor":"native.slice","authority":"audit","identity":"sha256:slice"}},{"kind":"result-pointer-provenance","backing":0,"length":1,"evidence":{"kind":"treaty","anchor":"native.slice","authority":"audit","identity":"sha256:slice"}},{"kind":"blocking","value":"nonblocking","evidence":{"kind":"docs","anchor":"native.slice","authority":"audit","identity":"sha256:slice"}}]}"""
            |> TreatyVerifier.parse
            |> Helpers.get

        let resultRaw =
            { Symbol = "slice"
              Target = "x86_64-pc-windows-msvc"
              NativeDependency = "native.slice"
              ParameterCount = 2
              PointerParameters = Set.singleton 0
              LengthParameters = Set.singleton 1
              OutParameters = Set.empty
              CallbackParameters = Set.empty
              ReturnsPointer = true
              RawFfiAuthenticated = true
              EvidenceIdentities = Set.singleton "sha256:slice" }

        let resultPlan =
            TreatyVerifier.planSafeAdapter resultRaw resultTreaty |> Helpers.get

        Assert.Equal(
            Some
                { BackingParameter = 0
                  LengthParameter = 1 },
            resultPlan.ResultProvenance
        )

        let contradictory =
            { resultTreaty with
                Facts =
                    resultTreaty.Facts
                    |> List.map (fun item ->
                        if item.Fact = ResultOwnership FfiBorrowed then
                            { item with
                                Fact = ResultOwnership FfiReturned }
                        else
                            item) }

        match TreatyVerifier.verify resultRaw [] contradictory with
        | Error errors -> Assert.Contains(errors, fun error -> error.Contains("requires borrowed pointer ownership"))
        | Ok _ -> Assert.Fail("owned result claimed borrowed provenance")

    [<Fact>]
    member _.``Callback adaptation requires policy containment and retained unregister``() =
        let raw =
            { Symbol = "visit"
              Target = "x86_64-pc-windows-msvc"
              NativeDependency = "native.visit"
              ParameterCount = 1
              PointerParameters = Set.empty
              LengthParameters = Set.empty
              OutParameters = Set.empty
              CallbackParameters = Set.singleton 0
              ReturnsPointer = false
              RawFfiAuthenticated = true
              EvidenceIdentities = Set.singleton "sha256:visit" }

        let evidence =
            { Kind = "treaty"
              Anchor = "native.visit"
              Authority = "audit"
              Identity = "sha256:visit" }

        let treaty facts =
            { SchemaVersion = "buk.ffi-treaty.v1"
              Symbol = "visit"
              Target = Some raw.Target
              Facts = facts |> List.map (fun fact -> { Fact = fact; Evidence = evidence }) }

        match TreatyVerifier.planSafeAdapter raw (treaty [ TreatyFact.Blocking NonBlocking ]) with
        | Error errors ->
            Assert.Contains("NeedsCallbackPolicy", errors)
            Assert.Contains("NeedsCallbackPanicContainment", errors)
        | Ok _ -> Assert.Fail("callback policy was guessed")

        let retained =
            treaty
                [ TreatyFact.Blocking NonBlocking
                  CallbackPolicy(Many, Serialized, NonReentrant, RegisteringContext)
                  CallbackPanic(MapPanicTo -1L)
                  TreatyRetainedUntil "registration" ]

        match TreatyVerifier.planSafeAdapter raw retained with
        | Error errors -> Assert.Contains("NeedsCallbackUnregister", errors)
        | Ok _ -> Assert.Fail("retained callback unregister was guessed")

        let complete =
            { retained with
                Facts =
                    retained.Facts
                    @ [ { Fact = CallbackUnregister("visit_stop", "quiescent-before-return")
                          Evidence = evidence } ] }

        let plan = TreatyVerifier.planSafeAdapter raw complete |> Helpers.get
        Assert.Equal(Some("visit_stop", "quiescent-before-return"), plan.CallbackUnregister)
        Assert.Equal(Some(MapPanicTo -1L), plan.PanicContainment)

    [<Fact>]
    member _.``Treaty error conventions identify ordered capture boundaries``() =
        let evidence =
            { Kind = "platform-contract"
              Anchor = "native.read"
              Authority = "audit"
              Identity = "sha256:read" }

        let raw =
            { Symbol = "read"
              Target = "x86_64-pc-windows-msvc"
              NativeDependency = "native.read"
              ParameterCount = 0
              PointerParameters = Set.empty
              LengthParameters = Set.empty
              OutParameters = Set.empty
              CallbackParameters = Set.empty
              ReturnsPointer = false
              RawFfiAuthenticated = true
              EvidenceIdentities = Set.singleton evidence.Identity }

        let treaty convention =
            { SchemaVersion = "buk.ffi-treaty.v1"
              Symbol = raw.Symbol
              Target = Some raw.Target
              Facts =
                [ { Fact = TreatyFact.Blocking NonBlocking
                    Evidence = evidence }
                  { Fact = ErrorConvention convention
                    Evidence = evidence } ] }

        let errno = TreatyVerifier.planSafeAdapter raw (treaty "errno") |> Helpers.get
        Assert.Equal(Some Errno, errno.ErrorConvention)
        Assert.Equal(Some "errno", errno.ImmediateErrorCapture)

        match TreatyVerifier.planSafeAdapter raw (treaty "guess-by-name") with
        | Error errors -> Assert.Contains(errors, fun error -> error.Contains("unsupported foreign error convention"))
        | Ok _ -> Assert.Fail("expected unknown error convention rejection")

    [<Fact>]
    member _.``Native LinkPlan preserves typed logical order and content identity``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-native-plan-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let objectPath = Path.Combine(root, "main.obj")
        let archivePath = Path.Combine(root, "basic.lib")
        let runtimePath = Path.Combine(root, "basic.dll")
        File.WriteAllBytes(objectPath, [| 0uy |])
        File.WriteAllBytes(archivePath, [| 1uy; 2uy; 3uy |])
        File.WriteAllBytes(runtimePath, [| 4uy; 5uy |])

        let input =
            { Dependency = "basic"
              Id = "basic-static"
              Kind = StaticArchive
              Path = Some archivePath
              SdkName = None
              Identity = File.ReadAllBytes archivePath |> ContentHash.ofBytes }

        let plan =
            Buk.Compiler.Service.createLinkPlanManyWithNative
                (Target.admittedHost () |> Helpers.get)
                (Helpers.nativeLinker ())
                [ objectPath ]
                (Path.Combine(root, "main.exe"))
                [ input ]
                [ NativeInput input.Id ]
                { Payloads =
                    [ { Id = "basic-runtime"
                        SourcePath = runtimePath
                        Destination = "lib\\basic.dll"
                        Loader = "basic.dll"
                        Identity = File.ReadAllBytes runtimePath |> ContentHash.ofBytes } ] }
            |> Helpers.get

        Assert.Equal("lib/basic.dll", plan.Runtime.Payloads.Head.Destination)
        Assert.True(Buk.Compiler.Service.verifyLinkPlan plan |> Result.isOk)

        Assert.True(
            Buk.Compiler.Service.verifyLinkPlan
                { plan with
                    NativeOrder = [ NativeInput "forged" ] }
            |> Result.isError
        )

        Assert.True(
            Buk.Compiler.Service.verifyLinkPlan
                { plan with
                    Runtime =
                        { Payloads =
                            [ plan.Runtime.Payloads.Head
                              { plan.Runtime.Payloads.Head with
                                  Id = "collision"
                                  Destination = "lib" } ] } }
            |> Result.isError
        )

        Assert.True(
            Buk.Compiler.Service.verifyLinkPlan
                { plan with
                    Runtime =
                        { Payloads =
                            [ { plan.Runtime.Payloads.Head with
                                  Destination = Path.GetFileName plan.OutputPath } ] } }
            |> Result.isError
        )

    [<Fact>]
    member _.``Manifest resolves logical native inputs without raw linker flags``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-native-manifest-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; export func Main(): i32 { return 0; }")
        File.WriteAllBytes(Path.Combine(root, "vendor", "basic.lib"), [| 1uy |])
        File.WriteAllBytes(Path.Combine(root, "vendor", "basic.dll"), [| 2uy |])

        let target = Target.admittedHost () |> Helpers.get

        let manifest =
            """[package]
name = "native_test"
kind = "executable"
root = "src"
entry = "src/main.buk"

[unsafe]
reasons = "strict"
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Raw"]

[native.basic]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []

[native.basic.targets."$TARGET"]
order = [{ input = "basic" }]
runtime = [
  { id = "basic-runtime", path = "vendor/basic.dll", destination = "basic.dll", loader = "basic.dll" },
]

[native.basic.targets."$TARGET".inputs.basic]
kind = "import-library"
path = "vendor/basic.lib"
deployment = "packaged"
loader = "basic.dll"
runtime = "basic-runtime"
"""
                .Replace("$TARGET", target.Triple)

        File.WriteAllText(Path.Combine(root, "buk.toml"), manifest)

        let snapshot =
            Loader.load (Path.Combine(root, "buk.toml")) target "debug" "test"
            |> Helpers.get

        Assert.True(snapshot.Manifest.StrictUnsafeReasons)
        Assert.Equal<string list>([ "Basic.Raw" ], snapshot.Manifest.RawFfiModules)
        let native = snapshot.Manifest.NativeDependencies.Head.Targets.Head
        Assert.Equal(ManifestImportLibrary, native.Inputs.Head.Kind)
        Assert.Equal("basic.dll", native.Runtime.Head.Destination)
        Assert.Single(snapshot.NativeInputs) |> ignore
        Assert.Single(snapshot.RuntimePayloads) |> ignore
        Loader.writeLock snapshot |> ignore
        File.WriteAllBytes(Path.Combine(root, "vendor", "basic.lib"), [| 3uy |])

        let changed =
            Loader.load (Path.Combine(root, "buk.toml")) target "debug" "test"
            |> Helpers.get

        Assert.True(Loader.verifyLock changed |> Result.isError)

    [<Fact; Trait("Category", "Package")>]
    member _.``Native headers include trees and treaties participate in the lock``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-native-resources-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        Directory.CreateDirectory(Path.Combine(root, "vendor", "include", "nested"))
        |> ignore

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; export func Main(): i32 { return 0; }")
        let header = Path.Combine(root, "vendor", "api.h")
        let nested = Path.Combine(root, "vendor", "include", "nested", "detail.h")
        let treaty = Path.Combine(root, "vendor", "api.treaty")
        File.WriteAllText(header, "int answer(void);")
        File.WriteAllText(nested, "#define ANSWER 42")
        File.WriteAllText(treaty, "{}")
        let target = Target.admittedHost () |> Helpers.get
        let sdkName = if OperatingSystem.IsWindows() then "Kernel32.lib" else "m"

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            """[package]
name = "native_resources"
kind = "executable"
root = "src"
entry = "src/main.buk"

[native.api]
headers = ["vendor/api.h"]
include_roots = ["vendor/include"]
treaties = ["vendor/api.treaty"]

[native.api.targets."$TARGET"]
order = [{ input = "system" }]

[native.api.targets."$TARGET".inputs.system]
kind = "system-library"
name = "$SDK"
"""
                .Replace("$TARGET", target.Triple)
                .Replace("$SDK", sdkName)
        )

        let manifest = Path.Combine(root, "buk.toml")

        let load () =
            Loader.load manifest target "debug" "test" |> Helpers.get

        let assertStale (path: string) (text: string) =
            let snapshot = load ()
            Loader.writeLock snapshot |> ignore
            File.AppendAllText(path, text)
            Assert.True(Loader.verifyLock (load ()) |> Result.isError)

        assertStale header "\nint changed(void);"
        assertStale nested "\n#define CHANGED 1"
        assertStale treaty "\n"

    [<Fact; HostileTestId("FFI-RAW-AUTHORITY-FORGERY")>]
    member _.``RawFfi authority requires a compiler-signed matching generation receipt``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-ffi-authority-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let header = Path.Combine(root, "vendor", "basic.h")
        File.Copy(Path.Combine(repository, "tests", "fixtures", "ffi", "basic.h"), header)
        let output = Path.Combine(root, "src", "Basic.buk")
        let target = Target.admittedHost () |> Helpers.get
        let sdkName = if OperatingSystem.IsWindows() then "Kernel32.lib" else "c"

        FfiBindgen.generateConfigured
            { Target = target.Triple
              ClangPath = "clang"
              IncludeRoots = []
              Defines = []
              ClangOptions = [] }
            header
            "Basic.Raw"
            "basic"
            output
        |> Helpers.get
        |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"""[package]
name = "basic_raw"
kind = "library"
root = "src"

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Raw"]

[native.basic]
headers = ["vendor/basic.h"]

[native.basic.targets."{target.Triple}"]
order = [{{ input = "system" }}]

[native.basic.targets."{target.Triple}".inputs.system]
kind = "system-library"
name = "{sdkName}"
"""
        )

        let snapshot =
            Loader.load (Path.Combine(root, "buk.toml")) target "debug" "test"
            |> Helpers.get

        Assert.True((FfiBindgen.authenticate snapshot).IsSome)
        File.AppendAllText(output, "// tampered")
        Assert.True((FfiBindgen.authenticate snapshot).IsNone)

        FfiBindgen.grantResolvedAuthority (Set.singleton "basic_raw") snapshot
        |> Helpers.get
        |> ignore

        Assert.True((FfiBindgen.authenticate snapshot).IsSome)

        File.AppendAllText(Path.Combine(root, "buk.toml"), "\n# manifest identity changed\n")

        let changed =
            Loader.load (Path.Combine(root, "buk.toml")) (Target.admittedHost () |> Helpers.get) "debug" "test"
            |> Helpers.get

        Assert.True((FfiBindgen.authenticate changed).IsNone)

    [<Fact; Trait("Category", "FFI")>]
    member _.``resolved authority approves only explicitly selected package identities``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-authority-subset-" + Guid.NewGuid().ToString("N"))

        let dependency directory packageName moduleName =
            let path = Path.Combine(root, directory)
            Directory.CreateDirectory(Path.Combine(path, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(path, "src", "main.buk"),
                $"module {moduleName}; export trusted func Boundary(value: i32): i32 {{ return value; }}"
            )

            File.WriteAllText(
                Path.Combine(path, "buk.toml"),
                $"[package]\nname = \"{packageName}\"\nkind = \"library\"\nroot = \"src\"\n"
            )

        dependency "allowed" "authority_allowed" "Authority.Allowed"
        dependency "denied" "authority_denied" "Authority.Denied"
        Directory.CreateDirectory(Path.Combine(root, "app", "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "app", "src", "main.buk"),
            "module Main; export func Main(): i32 { return 42; }"
        )

        let manifest = Path.Combine(root, "app", "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"authority_app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nallowed = { path = \"../allowed\" }\ndenied = { path = \"../denied\" }\n"
        )

        let snapshot =
            Loader.load manifest (Target.admittedHost () |> Helpers.get) "debug" "test"
            |> Helpers.get

        let dependencySnapshot name =
            snapshot.Dependencies |> List.find (fst >> (=) name) |> snd

        Assert.True(FfiBindgen.grantResolvedAuthority Set.empty snapshot |> Result.isError)

        let grantPath =
            FfiBindgen.grantResolvedAuthority (Set.singleton "authority_allowed") snapshot
            |> Helpers.get

        Assert.True((FfiBindgen.authenticateTrustedIn snapshot (dependencySnapshot "allowed")).IsSome)
        Assert.True((FfiBindgen.authenticateTrustedIn snapshot (dependencySnapshot "denied")).IsNone)

        let grant =
            System.Text.Json.JsonSerializer.Deserialize<ResolvedAuthorityGrant>(File.ReadAllText grantPath)

        Assert.Equal("buk.resolved-authority.v5", grant.Schema)

        { grant with
            Schema = "buk.resolved-authority.v2" }
        |> System.Text.Json.JsonSerializer.Serialize
        |> fun value -> File.WriteAllText(grantPath, value)

        Assert.True((FfiBindgen.authenticateTrustedIn snapshot (dependencySnapshot "allowed")).IsNone)

    [<Theory; Trait("Category", "FFI")>]
    [<InlineData("app-body", true); InlineData("app-function", true); InlineData("app-module", true)>]
    [<InlineData("mid-body", true); InlineData("sibling-body", true); InlineData("profile", true)>]
    [<InlineData("trusted-body", false); InlineData("leaf-body", false); InlineData("unselected-body", false)>]
    [<InlineData("drop-request", false); InlineData("add-trusted", false); InlineData("add-canonical", false)>]
    [<InlineData("manifest", false); InlineData("leaf-manifest", false); InlineData("raw-request", false)>]
    [<InlineData("native-input", false); InlineData("runtime", false); InlineData("resource", false)>]
    [<InlineData("retarget", false); InlineData("add-edge", false); InlineData("remove-edge", false)>]
    [<InlineData("target", false); InlineData("toolchain", false); InlineData("compiler", false)>]
    [<InlineData("old-schema", false); InlineData("signature", false); InlineData("scope-tamper", false)>]
    [<InlineData("requests-signed", false); InlineData("selected-signed", false); InlineData("scope-reordered", false)>]
    [<InlineData("requests-reordered", false);
      InlineData("requests-duplicated", false);
      InlineData("foreign-snapshot", false)>]
    [<InlineData("unknown-json", false); InlineData("duplicate-json", false); InlineData("nested-duplicate-json", false)>]
    [<InlineData("native-order", false); InlineData("source-kind-signed", false); InlineData("scope-duplicated", false)>]
    [<InlineData("same-location-case", true)>]
    [<InlineData("app-remove-member", true); InlineData("app-rename-member", true)>]
    [<InlineData("leaf-add-member", false);
      InlineData("leaf-remove-member", false);
      InlineData("leaf-rename-member", false)>]
    member _.``authority scope binds current requests and complete downward closures``(change: string, accepted: bool) =
        let root = Helpers.testArtifactRoot ("authority-scope-" + change)
        let target = Target.admittedHost () |> Helpers.get

        let write relative (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        let package directory name source dependencies =
            write (directory + "/src/main.buk") source

            write
                (directory + "/buk.toml")
                ($"[package]\nname = \"{name}\"\nversion = \"0.1.0\"\nkind = \"library\"\nroot = \"src\"\n"
                 + dependencies)

        package "leaf" "scope-leaf" "module Leaf; export func Value(): i32 { return 1; }" ""

        package
            "trusted"
            "scope-trusted"
            "module Trusted; export trusted func Boundary(value: i32): i32 { return value; }"
            "[dependencies]\nleaf = { path = \"../leaf\" }\n"

        package
            "mid"
            "scope-mid"
            "module Mid; export func Value(): i32 { return 2; }"
            "[dependencies]\ntrusted = { path = \"../trusted\" }\n"

        package "sibling" "scope-sibling" "module Sibling; export func Value(): i32 { return 3; }" ""

        package
            "unselected"
            "scope-unselected"
            "module Unselected; export trusted func Boundary(value: i32): i32 { return value; }"
            ""

        package
            "app"
            "scope-app"
            "module Main; export func Main(): i32 { return 42; }"
            "[dependencies]\nmid = { path = \"../mid\" }\nsibling = { path = \"../sibling\" }\nunselected = { path = \"../unselected\" }\n"

        write "app/src/spare.buk" "module Spare; func Spare(): i32 { return 0; }"
        write "leaf/src/spare.buk" "module Leaf.Spare; func Spare(): i32 { return 0; }"

        for file in [ "input.lib"; "input.dll"; "header.h" ] do
            write ("app/vendor/" + file) "initial native bytes"

        File.AppendAllText(
            Path.Combine(root, "app/buk.toml"),
            $"\n[native.api]\nheaders = [\"vendor/header.h\"]\n[native.api.targets.\"{target.Triple}\"]\norder = [{{ input = \"api\" }}]\nruntime = [{{ id = \"payload\", path = \"vendor/input.dll\", destination = \"input.dll\", loader = \"input.dll\" }}]\n[native.api.targets.\"{target.Triple}\".inputs.api]\nkind = \"import-library\"\npath = \"vendor/input.lib\"\ndeployment = \"packaged\"\nloader = \"input.dll\"\nruntime = \"payload\"\n"
        )

        let load () =
            Loader.load (Path.Combine(root, "app/buk.toml")) target "debug" "test"
            |> Helpers.get

        let find name snapshot =
            AuthorityScope.packages snapshot
            |> List.find (fun package -> package.Manifest.Name = name)

        let original = load ()

        let grantPath =
            FfiBindgen.grantResolvedAuthority (Set.singleton "scope-trusted") original
            |> Helpers.get

        let originalBytes = File.ReadAllBytes grantPath

        let grant =
            System.Text.Json.JsonSerializer.Deserialize<ResolvedAuthorityGrant>(originalBytes)

        Assert.True((FfiBindgen.authenticateTrustedIn original (find "scope-trusted" original)).IsSome)
        Assert.True((FfiBindgen.authenticateTrustedIn original (find "scope-unselected" original)).IsNone)
        Assert.Equal(2, grant.Requests.Length)

        for row in grant.Scope.Packages do
            Assert.Equal(
                List.contains row.Package [ "scope-trusted"; "scope-leaf"; "scope-unselected" ],
                row.SourceBound
            )

            Assert.Equal(row.SourceBound, row.SourceIdentity <> "")

        let save signed (value: ResolvedAuthorityGrant) =
            let value =
                if not signed then
                    value
                else
                    let payload =
                        StructuralFingerprint.ofValue { value with Signature = "" }
                        |> ContentHash.value
                        |> System.Text.Encoding.UTF8.GetBytes

                    let entropy =
                        System.Text.Encoding.UTF8.GetBytes "buk-authority-v1:resolved-authority-grant"

                    let signature =
                        if OperatingSystem.IsWindows() then
                            UserDataProtection.protect payload entropy
                            |> Convert.ToBase64String
                            |> fun bytes -> "dpapi:" + bytes
                        else
                            let key =
                                Environment.GetEnvironmentVariable "BUK_AUTHORITY_SIGNING_KEY"
                                |> System.Text.Encoding.UTF8.GetBytes
                                |> System.Security.Cryptography.SHA256.HashData

                            use hmac = new System.Security.Cryptography.HMACSHA256(key)

                            hmac.ComputeHash(Array.concat [ entropy; [| 0uy |]; payload ])
                            |> Convert.ToHexString
                            |> fun bytes -> "hmac-sha256:" + bytes.ToLowerInvariant()

                    { value with Signature = signature }

            File.WriteAllText(grantPath, System.Text.Json.JsonSerializer.Serialize value)

        let append relative (text: string) =
            File.AppendAllText(Path.Combine(root, relative), text)

        match change with
        | "app-body" -> write "app/src/main.buk" "module Main; export func Main(): i32 { return 43; }"
        | "app-function" -> append "app/src/main.buk" "\nfunc Added(): i32 { return 44; }"
        | "app-module" -> write "app/src/extra.buk" "module Extra; export func Value(): i32 { return 45; }"
        | "app-remove-member" -> File.Delete(Path.Combine(root, "app/src/spare.buk"))
        | "app-rename-member" ->
            File.Move(Path.Combine(root, "app/src/spare.buk"), Path.Combine(root, "app/src/renamed.buk"))
        | "leaf-add-member" -> write "leaf/src/extra.buk" "module Leaf.Extra; func Added(): i32 { return 0; }"
        | "leaf-remove-member" -> File.Delete(Path.Combine(root, "leaf/src/spare.buk"))
        | "leaf-rename-member" ->
            File.Move(Path.Combine(root, "leaf/src/spare.buk"), Path.Combine(root, "leaf/src/renamed.buk"))
        | "mid-body" -> append "mid/src/main.buk" "\nfunc Added(): i32 { return 46; }"
        | "sibling-body" -> append "sibling/src/main.buk" "\n// ordinary sibling edit"
        | "trusted-body" -> append "trusted/src/main.buk" "\n// requesting package edit"
        | "leaf-body" -> append "leaf/src/main.buk" "\nfunc Private(): i32 { return 47; }"
        | "unselected-body" -> append "unselected/src/main.buk" "\n// unselected requester edit"
        | "drop-request" ->
            write "unselected/src/main.buk" "module Unselected; export func Boundary(value: i32): i32 { return value; }"
        | "add-trusted" -> append "app/src/main.buk" "\nexport trusted func Boundary(value: i32): i32 { return value; }"
        | "add-canonical" -> append "app/src/main.buk" "\nexport interface Option { func Value(self): i32; }"
        | "manifest" -> append "app/buk.toml" "\n# complete manifest bytes matter"
        | "leaf-manifest" -> append "leaf/buk.toml" "\n# closure manifest edit"
        | "raw-request" -> append "app/buk.toml" "\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n"
        | "native-input" -> append "app/vendor/input.lib" "changed"
        | "runtime" -> append "app/vendor/input.dll" "changed"
        | "resource" -> append "app/vendor/header.h" "changed"
        | "old-schema" ->
            save
                false
                { grant with
                    Schema = "buk.resolved-authority.v4" }
        | "signature" -> save false { grant with Signature = "forged" }
        | "compiler" ->
            save
                true
                { grant with
                    Scope =
                        { grant.Scope with
                            CompilerBuildIdentity = "different compiler" } }
        | "scope-tamper" ->
            save
                false
                { grant with
                    Scope = { grant.Scope with Identity = "forged" } }
        | "requests-signed" -> save true { grant with Requests = grant.Packages }
        | "selected-signed" ->
            save
                true
                { grant with
                    Packages = grant.Packages @ grant.Packages }
        | "scope-reordered" ->
            save
                true
                { grant with
                    Scope =
                        { grant.Scope with
                            Packages = List.rev grant.Scope.Packages } }
        | "scope-duplicated" ->
            save
                true
                { grant with
                    Scope =
                        { grant.Scope with
                            Packages = grant.Scope.Packages @ grant.Scope.Packages } }
        | "source-kind-signed" ->
            save
                true
                { grant with
                    Scope =
                        { grant.Scope with
                            Packages =
                                grant.Scope.Packages
                                |> List.map (fun row -> { row with SourceKind = "registry" }) } }
        | "requests-reordered" ->
            save
                true
                { grant with
                    Requests = List.rev grant.Requests }
        | "requests-duplicated" ->
            save
                true
                { grant with
                    Requests = grant.Requests @ grant.Requests }
        | "unknown-json" ->
            File.WriteAllText(
                grantPath,
                System.Text.Encoding.UTF8.GetString(originalBytes).Insert(1, "\"Unknown\": 1,")
            )
        | "duplicate-json" ->
            File.WriteAllText(
                grantPath,
                System.Text.Encoding.UTF8
                    .GetString(originalBytes)
                    .Replace("\"Root\":", "\"Root\": \"ignored\", \"Root\":")
            )
        | "nested-duplicate-json" ->
            File.WriteAllText(
                grantPath,
                System.Text.Encoding.UTF8
                    .GetString(originalBytes)
                    .Replace(
                        "\"CompilerBuildIdentity\":",
                        "\"CompilerBuildIdentity\": \"ignored\", \"CompilerBuildIdentity\":"
                    )
            )
        | "profile"
        | "retarget"
        | "add-edge"
        | "remove-edge"
        | "target"
        | "toolchain"
        | "foreign-snapshot"
        | "native-order"
        | "same-location-case" -> ()
        | _ -> failwithf "unknown authority scope injection %s" change

        let current =
            if change = "same-location-case" && OperatingSystem.IsWindows() then
                Loader.load (Path.Combine(root, "app/buk.toml").ToUpperInvariant()) target "debug" "test"
                |> Helpers.get
            else
                load ()

        let current =
            match change with
            | "profile" -> { current with Profile = "o2" }
            | "retarget" ->
                { current with
                    Dependencies =
                        current.Dependencies
                        |> List.map (fun (alias, dependency) ->
                            alias,
                            if alias = "sibling" then
                                find "scope-leaf" current
                            else
                                dependency) }
            | "add-edge" ->
                { current with
                    Dependencies = ("added", find "scope-leaf" current) :: current.Dependencies }
            | "remove-edge" ->
                { current with
                    Dependencies = current.Dependencies |> List.filter (fst >> (<>) "sibling") }
            | "target" ->
                { current with
                    Target =
                        { current.Target with
                            DataLayout = current.Target.DataLayout + "-changed" } }
            | "toolchain" ->
                { current with
                    ToolchainIdentity = "changed toolchain" }
            | "native-order" ->
                { current with
                    NativeOrder = [ ResolvedWholeArchive current.NativeInputs.Head.Id ] }
            | _ -> current

        let trusted =
            if change = "foreign-snapshot" then
                find "scope-trusted" original
            else
                find "scope-trusted" current

        Assert.Equal(accepted, (FfiBindgen.authenticateTrustedIn current trusted).IsSome)

        if accepted then
            Assert.Equal<byte>(originalBytes, File.ReadAllBytes grantPath)

            let scope =
                AuthorityScope.compute
                    System.Threading.CancellationToken.None
                    CompilerBuildIdentity.value.Value
                    (grant.Scope.Packages |> List.filter _.RequestsAuthority |> List.map _.Location)
                    current
                    (AuthorityScope.packages current)

            Assert.Equal(grant.Scope, scope)

            if change <> "profile" && change <> "same-location-case" then
                Assert.NotEqual(original.Identity, current.Identity)
        elif change <> "foreign-snapshot" then
            let diagnostic =
                { Id = "SEM122"
                  Category = Semantic
                  Stage = "binding"
                  FileId = None
                  Range = None
                  Message = "missing trusted authority"
                  Related = []
                  Fixes = []
                  Notes = [] }

            let explanation =
                FfiBindgen.explainMissingAuthority current trusted [ diagnostic ]
                |> List.exactlyOne

            Assert.Equal("PRJ032", explanation.Id)

            let fact =
                match change with
                | "native-input"
                | "native-order"
                | "runtime"
                | "resource" -> "native inputs"
                | "manifest"
                | "leaf-manifest"
                | "raw-request" -> "manifest bytes"
                | "trusted-body"
                | "leaf-body"
                | "unselected-body"
                | "leaf-add-member"
                | "leaf-remove-member"
                | "leaf-rename-member" -> "requesting closure source"
                | "add-trusted"
                | "add-canonical"
                | "drop-request" -> "authority requests"
                | "compiler" -> "compiler build identity"
                | "toolchain" -> "toolchain identity"
                | "target" -> "target identity"
                | _ -> "existing grant"

            Assert.Contains(explanation.Notes, fun note -> note.Contains(fact, StringComparison.Ordinal))

    [<Fact; Trait("Category", "FFI")>]
    member _.``numeric authority state and image identities consume one bounded capture``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; export trusted func Boundary(value: i32): i32 { return value; } export func Main(): i32 { return 42; }"

        let manifest = Path.Combine(root, "buk.toml")

        let snapshot =
            Loader.load manifest (Target.admittedHost () |> Helpers.get) "debug" "test"
            |> Helpers.get

        let path =
            FfiBindgen.grantResolvedAuthority (Set.singleton "test") snapshot |> Helpers.get

        let bytes = File.ReadAllBytes path

        let capture limits =
            FfiBindgen.captureAuthorities (BuildRequest.ofProcess ()) limits snapshot

        let first = capture QueryLimits.defaults |> Helpers.get
        use cancelled = new System.Threading.CancellationTokenSource()
        cancelled.Cancel()

        Assert.Equal(
            Error CompilationCancelled,
            FfiBindgen.captureAuthorities
                (BuildRequest.withCancellation cancelled.Token (BuildRequest.ofProcess ()))
                QueryLimits.defaults
                snapshot
        )

        let inputs = FfiBindgen.capturedInputs first

        let foreign =
            { snapshot with
                Profile = "foreign snapshot" }

        let raw, trusted, canonical = FfiBindgen.authoritiesFor first foreign
        Assert.True(raw.IsNone && trusted.IsNone && canonical.IsNone)
        Assert.True((FfiBindgen.authenticateTrustedIn snapshot foreign).IsNone)
        File.Delete path
        Assert.True((FfiBindgen.capturedState first |> List.exactlyOne).Trusted)
        let absent = capture QueryLimits.defaults |> Helpers.get
        Assert.False((FfiBindgen.capturedState absent |> List.exactlyOne).Trusted)
        Assert.NotEqual<(string * string option) list>(inputs, FfiBindgen.capturedInputs absent)
        File.WriteAllBytes(path, bytes)
        let restored = capture QueryLimits.defaults |> Helpers.get
        Assert.Equal<(string * string option) list>(inputs, FfiBindgen.capturedInputs restored)
        Assert.True((FfiBindgen.capturedState restored |> List.exactlyOne).Trusted)

        match
            capture
                { QueryLimits.defaults with
                    MaxManifestBytes = bytes.Length - 1 }
        with
        | Error(CompilationCapacity capacity) -> Assert.Equal("authority-bytes", capacity.Limit)
        | result -> Assert.Fail($"expected bounded authority image rejection, got {result}")

    [<Fact; Trait("Category", "FFI")>]
    member _.``canonical semantic authority is exact and bound to the resolved root location``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-canonical-authority-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            "[package]\nname = \"Buk.Std.Kernel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Std.Kernel; export union Option[T] { None, Some(T) }"
        )

        let target = Target.admittedHost () |> Helpers.get

        let snapshot =
            Loader.load (Path.Combine(root, "buk.toml")) target "debug" "test"
            |> Helpers.get

        Assert.True((FfiBindgen.authenticateCanonicalStd snapshot).IsNone)

        let grantPath =
            FfiBindgen.grantResolvedAuthority (Set.singleton "Buk.Std.Kernel") snapshot
            |> Helpers.get

        let authority = FfiBindgen.authenticateCanonicalStd snapshot |> Option.get
        let optionType = AuthenticatedTypeIdentity.stableKey OptionType

        let optionProtocol =
            BuiltinProtocolIdentity.stableKey BuiltinProtocolIdentity.Option

        let resultType = AuthenticatedTypeIdentity.stableKey ResultType

        Assert.True(Ffi.authorizeCanonicalStd "Buk.Std.Kernel" optionType authority)
        Assert.True(Ffi.authorizeCanonicalStd "Buk.Std.Kernel" optionProtocol authority)
        Assert.False(Ffi.authorizeCanonicalStd "Buk.Std.Kernel" resultType authority)

        let copied =
            Path.Combine(Path.GetTempPath(), "buk-counterfeit-std-authority-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(copied, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(copied, ".buk")) |> ignore
        File.Copy(Path.Combine(root, "buk.toml"), Path.Combine(copied, "buk.toml"))
        File.Copy(Path.Combine(root, "src", "main.buk"), Path.Combine(copied, "src", "main.buk"))

        File.Copy(grantPath, Path.Combine(copied, ".buk", Path.GetFileName grantPath))

        let relocated =
            Loader.load (Path.Combine(copied, "buk.toml")) target "debug" "test"
            |> Helpers.get

        Assert.True((FfiBindgen.authenticateCanonicalStd relocated).IsNone)

        File.AppendAllText(Path.Combine(copied, "src", "main.buk"), "\n// stale identity")

        let stale =
            Loader.load (Path.Combine(copied, "buk.toml")) target "debug" "test"
            |> Helpers.get

        Assert.True((FfiBindgen.authenticateCanonicalStd stale).IsNone)

    [<Fact; Trait("Category", "Async"); Trait("Category", "FFI")>]
    member _.``trusted suspension authority is exact and stale grants fail closed``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-trusted-authority-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let manifest = Path.Combine(root, "buk.toml")
        let source = Path.Combine(root, "src", "runtime.buk")

        File.WriteAllText(
            manifest,
            """[package]
name = "trusted_runtime"
version = "0.1.0"
kind = "library"
root = "src"
"""
        )

        File.WriteAllText(
            source,
            "module Trusted.Runtime; export trusted func SuspendExecutionOnce(value: i32): i32 { return value; }"
        )

        let load () =
            Loader.load manifest (Target.admittedHost () |> Helpers.get) "debug" "test"
            |> Helpers.get

        let snapshot = load ()

        FfiBindgen.grantResolvedAuthority (Set.singleton "trusted_runtime") snapshot
        |> Helpers.get
        |> ignore

        let authority = FfiBindgen.authenticateTrusted snapshot |> Option.get

        let park =
            Ffi.trustedFunctionKey "trusted_runtime" "Trusted.Runtime" "SuspendExecutionOnce"

        let renamed = Ffi.trustedFunctionKey "trusted_runtime" "Trusted.Runtime" "Renamed"
        Assert.Equal(Some TrustedSuspendExecution, Ffi.trustedPrimitive "trusted_runtime" park authority)
        Assert.True((Ffi.trustedPrimitive "trusted_runtime" renamed authority).IsNone)

        File.WriteAllText(
            source,
            "module Trusted.Runtime; export trusted func Renamed(value: i32): i32 { return value; }"
        )

        let changed = load ()
        Assert.True((FfiBindgen.authenticateTrusted changed).IsNone)

        FfiBindgen.grantResolvedAuthority (Set.singleton "trusted_runtime") changed
        |> Helpers.get
        |> ignore

        let changedAuthority = FfiBindgen.authenticateTrusted changed |> Option.get
        Assert.Equal(Some TrustedSuspendExecution, Ffi.trustedPrimitive "trusted_runtime" renamed changedAuthority)
        Assert.True((Ffi.trustedPrimitive "trusted_runtime" park changedAuthority).IsNone)

    [<Fact; Trait("Category", "Async"); Trait("Category", "Semantics"); HostileTestId("FFI-SUSPEND-UNGRANTED")>]
    member _.``trusted suspension declaration requires exact resolved authority``() =
        let package = "trusted_runtime"

        let source =
            "module Trusted.Runtime; export trusted func SuspendExecutionOnce(value: i32): i32 { return value; }"

        match
            source
            |> Helpers.parse
            |> Binding.bindPackageModule package None None None (Helpers.semanticContext ())
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM306")
        | Ok _ -> failwith "ungranted trusted declaration was admitted"

        let declaration =
            Ffi.trustedFunctionKey package "Trusted.Runtime" "SuspendExecutionOnce"

        let authority =
            Ffi.grantTrusted true package (Map.ofList [ declaration, TrustedSuspendExecution ]) "test receipt"
            |> Helpers.get

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule package None (Some authority) None (Helpers.semanticContext ())
            |> Helpers.get

        Assert.Equal(Some SuspendExecution, bound.Functions |> List.exactlyOne |> _.CompilerPrimitive)

    [<Fact; Trait("Category", "Async"); Trait("Category", "Semantics"); HostileTestId("FFI-SUSPEND-SIGNATURE")>]
    member _.``trusted suspension declaration rejects malformed structural neighbors``() =
        let package = "trusted_runtime"

        let declaration =
            Ffi.trustedFunctionKey package "Trusted.Runtime" "SuspendExecutionOnce"

        let authority =
            Ffi.grantTrusted true package (Map.ofList [ declaration, TrustedSuspendExecution ]) "test receipt"
            |> Helpers.get

        let malformed =
            [ "module Trusted.Runtime; export trusted func SuspendExecutionOnce(): i32 { return 0; }"
              "module Trusted.Runtime; export trusted func SuspendExecutionOnce(take value: i32): i32 { return value; }"
              "module Trusted.Runtime; export trusted func SuspendExecutionOnce(value: u32): u32 { return value; }"
              "module Trusted.Runtime; export trusted func SuspendExecutionOnce(value: i32): u32 { return 0; }"
              "module Trusted.Runtime; export trusted func SuspendExecutionOnce(value: i32): i32 fails i32 { return value; }"
              "module Trusted.Runtime; export trusted func SuspendExecutionOnce[T](value: T): T { return value; }" ]

        for source in malformed do
            match
                source
                |> Helpers.parse
                |> Binding.bindPackageModule package None (Some authority) None (Helpers.semanticContext ())
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM306")
            | Ok _ -> failwithf "malformed suspension primitive was admitted: %s" source

    [<Fact;
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "Semantics");
      HostileTestId("FFI-TRUSTED-UNGRANTED");
      HostileTestId("FFI-TRUSTED-SIGNATURE");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "ordinary-lookalike-denial", "FFI-TRUSTED-UNGRANTED");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "ungranted-denial", "FFI-TRUSTED-UNGRANTED");
      PrimitiveFamilyEvidence("trusted-runtime-bridges", "signature-shape-denial", "FFI-TRUSTED-SIGNATURE");
      PrimitiveFamilyEvidence("retained-foreign-callbacks", "ordinary-lookalike-denial", "FFI-TRUSTED-UNGRANTED")>]
    member _.``trusted member authority is exact and same-spelling methods stay ordinary``() =
        let package = "trusted_sync"

        let source =
            "module Trusted.Sync; export struct Mutex { Value: i32; @trusted(mutex-acquire) export func Lock(change self): i32 { return self.Value; } } export opaque Thread: i32 { export func Spawn(work: i32): i32 { return work; } } export struct ThreadHandle { Value: i32; export func Join(take self): i32 { return self.Value; } } export func Main(): i32 { let handle = ThreadHandle { Value: 22 }; return Thread.Spawn(20) + handle.Join(); }"

        let declaration = Ffi.trustedMemberKey package "Trusted.Sync" "Mutex" "Lock"

        let authority =
            Ffi.grantTrusted true package (Map.ofList [ declaration, TrustedMutexAcquire ]) "test receipt"
            |> Helpers.get

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule package None (Some authority) None (Helpers.semanticContext ())
            |> Helpers.get

        let primitive name =
            bound.Functions |> List.find (_.Name >> (=) name) |> _.ConcurrencyPrimitive

        Assert.Equal(Some MutexAcquire, primitive "Lock")
        Assert.True((primitive "Spawn").IsNone)
        Assert.True((primitive "Join").IsNone)

        match (bound.Functions |> List.find (_.Name >> (=) "Main")).Body.Statements with
        | [ BoundLocalDeclaration _; BoundReturn(_, expression, _) ] ->
            match expression.Kind with
            | BoundBinary(left, BoundAdd, right) ->
                match left.Kind, right.Kind with
                | BoundCall _, BoundCall _ -> ()
                | _ -> failwithf "same-spelling calls gained a compiler primitive: %A" expression
            | _ -> failwithf "same-spelling calls did not remain ordinary: %A" expression
        | statements -> failwithf "same-spelling calls gained a compiler primitive: %A" statements

        for primitive, spelling in TrustedPrimitive.all do
            let package = "trusted_invalid"

            let source =
                $"module Trusted.Invalid; @trusted({spelling}) export func Fake[T](value: T): T {{ return value; }} export func Main(): i32 {{ return 42; }}"

            let declaration = Ffi.trustedFunctionKey package "Trusted.Invalid" "Fake"

            let granted =
                Ffi.grantTrusted true package (Map.ofList [ declaration, primitive ]) "test hostile receipt"
                |> Helpers.get

            let bind authority =
                source
                |> Helpers.parse
                |> Binding.bindPackageModule package None authority None (Helpers.semanticContext ())

            Assert.True(bind None |> Result.isError, $"ungranted trusted primitive {spelling} was admitted")
            Assert.True(bind (Some granted) |> Result.isError, $"malformed trusted primitive {spelling} was admitted")

    [<Fact;
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "HIR");
      Trait("Category", "MIR");
      HostileTestId("RETAINED-CALLBACK-PHASE-FORGERY");
      PrimitiveFamilyEvidence("retained-foreign-callbacks", "hir-forgery-denial", "RETAINED-CALLBACK-PHASE-FORGERY");
      PrimitiveFamilyEvidence("retained-foreign-callbacks", "mir-forgery-denial", "RETAINED-CALLBACK-PHASE-FORGERY")>]
    member _.``forged thread intrinsic requires authenticated function authority``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context
        let package = "counterfeit"

        let source =
            "module Counterfeit; @move_only export opaque ThreadHandle: i32 { export func Create(): ThreadHandle { return ThreadHandle { Value: 42 }; } @trusted(retained-callback-finish) export func Join(take self): i32; export func Ordinary(take self): i32 { return self.Value; } } export func Main(): i32 { let handle = ThreadHandle.Create(); handle.Ordinary(); return 42; }"

        let authority =
            Ffi.grantTrusted
                true
                package
                (Map.ofList
                    [ Ffi.trustedMemberKey package "Counterfeit" "ThreadHandle" "Join", TrustedRetainedCallbackFinish ])
                "test receipt"
            |> Helpers.get

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule package None (Some authority) None context
            |> Helpers.get

        let main = bound.Functions |> List.find (_.Name >> (=) "Main")
        let hir = Hir.lower { Module = bound; Main = Some main }
        let verifiedHir = Hir.verify builtins hir |> Helpers.get

        let forge statement =
            match statement with
            | HirExpressionStatement(({ Kind = HirCall(target, _, _, [ operand ]) } as call), origin) ->
                HirExpressionStatement(
                    { call with
                        Kind = HirUnary(HirRetainedCallbackFinish target, operand) },
                    origin
                )
            | value -> value

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main.FunctionId then
                            { body with
                                Statements = body.Statements |> List.map forge }
                        else
                            body) }

        Assert.True(Hir.verify builtins forged |> Result.isError)

        let generic = Pipeline.lower builtins verifiedHir
        let mutable forgedCall = false

        let forgeMir (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = main.FunctionId then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.map (fun block ->
                                        { block with
                                            Instructions =
                                                block.Instructions
                                                |> List.map (function
                                                    | MirEvaluate(({ Kind = MirCall(target, [ operand ]) } as call)) ->
                                                        forgedCall <- true

                                                        MirEvaluate
                                                            { call with
                                                                Kind =
                                                                    MirUnary(
                                                                        MirRetainedCallbackFinish target,
                                                                        operand
                                                                    ) }
                                                    | instruction -> instruction) }) }
                        else
                            function') }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked forgeMir generic |> Result.isError)
        Assert.True(forgedCall)

    // CALLABLE-ENV-DROP-001 (CE7, early review s3 F2): every trusted concurrency surface whose
    // work or body may own resources declares it `must_drop func take`. For each of the four
    // kinds (retained callback start, structured callback scope, structured child start,
    // runtime host entry) the canonical marked header binds and a forged Std-shaped header with
    // an unmarked work type is not the trusted primitive's shape (SEM306). Runtime `Scope.Spawn`
    // types its work by an unbounded W and keeps its base shape (amendment K44), so that row
    // binds either way.
    [<Theory;
      InlineData("retained-callback-start");
      InlineData("structured-callback-scope");
      InlineData("structured-child-start");
      InlineData("runtime-host-entry");
      InlineData("runtime-scope-spawn");
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "Semantics")>]
    member _.``trusted callback start headers must carry the must_drop permission``(kind: string) =
        let threadPackage = "thread_work_permission"
        let kernelPackage = "Buk.Std.Kernel"

        let package, keys, canonical, header =
            match kind with
            | "retained-callback-start" ->
                threadPackage,
                [ Ffi.trustedFunctionKey threadPackage "Trusted.Thread" "Spawn", TrustedRetainedCallbackStart
                  Ffi.trustedMemberKey threadPackage "Trusted.Thread" "ThreadHandle" "Join",
                  TrustedRetainedCallbackFinish ],
                None,
                fun (work: string) ->
                    $"module Trusted.Thread; export union ThreadOutcome[T,E] {{ Completed(T), Failed(E), Panicked(i32), }} export opaque ThreadHandle[T,E]: ThreadOutcome[T,E] {{ @trusted(retained-callback-finish) export func Join(take self): ThreadOutcome[T,E]; }} type ThreadWork[T,E] = scoped must_drop func take(): T fails E; @move_only @must_drop @no_suspend export struct ThreadStartFailure[T,E] {{ Work: ThreadWork[T,E]; Error: i32; }} @move_only @must_drop @no_suspend export union ThreadSpawn[T,E] {{ Started(ThreadHandle[T,E]), NotStarted(ThreadStartFailure[T,E]), }} @trusted(retained-callback-start) export func Spawn[T,E]({work} work(): T fails E, in storage: Allocator): ThreadSpawn[T,E]; export func Main(): i32 {{ return 42; }}"
            | "structured-callback-scope" ->
                // The body discharge names the canonical Std.Kernel Discharge protocol.
                kernelPackage,
                [ Ffi.trustedFunctionKey kernelPackage "Std.Kernel" "Scope", TrustedStructuredCallbackScope ],
                Helpers.canonicalStdAuthority kernelPackage,
                fun work ->
                    $"module Std.Kernel; @default_noop export interface Discharge[T] {{ func Discharge(take value: T) [noalloc, no_panic, no_trap]; }} export view struct ThreadScope[E] {{ Capacity: usize; }} @trusted(structured-callback-scope) export func Scope[E](capacity: usize, {work} body(change ThreadScope[E]) fails E, using bodyDischarge: Discharge[scoped {work}(change ThreadScope[E]) fails E], in storage: Allocator): i32 fails AllocError; export func Main(): i32 {{ return 42; }}"
            | "structured-child-start" ->
                threadPackage,
                [ Ffi.trustedMemberKey threadPackage "Trusted.Thread" "ThreadScope" "Spawn", TrustedStructuredChildStart ],
                None,
                fun work ->
                    $"module Trusted.Thread; export view struct ThreadScope[E] {{ Capacity: usize; @trusted(structured-child-start) export func Spawn(change self, {work} work() fails E): i32; }} export func Main(): i32 {{ return 42; }}"
            | "runtime-host-entry" ->
                kernelPackage,
                [ Ffi.trustedMemberKey kernelPackage "Std.Kernel" "RuntimeHost" "Run", TrustedRuntimeHostEntry ],
                Helpers.canonicalStdAuthority kernelPackage,
                fun work ->
                    $"module Std.Kernel; @default_noop export interface Discharge[T] {{ func Discharge(take value: T) [noalloc, no_panic, no_trap]; }} struct RuntimeConfigStorage {{ Workers: usize; }} export opaque RuntimeConfig: RuntimeConfigStorage {{ }} export opaque Runtime[C]: RuntimeConfig {{ }} export union RuntimeRunError[E] {{ Start(AllocError), Body(E), }} export type RuntimeHostBody[C,R,E] = scoped {work}(Runtime[C]): R fails E suspends; export struct RuntimeHost {{ @trusted(runtime-host-entry) @generative(C) export func Run[C,R,E](config: RuntimeConfig, {work} body(Runtime[C]): R fails E suspends, using bodyDischarge: Discharge[RuntimeHostBody[C,R,E]], in storage: Allocator): R fails RuntimeRunError[E] {{ let runtime = Runtime[C] {{ Value: config }}; return (await body(runtime)) catch {{ error => fail RuntimeRunError[E].Body(error), }}; }} }} export func Main(): i32 {{ return 42; }}"
            | _ ->
                threadPackage,
                [ Ffi.trustedMemberKey threadPackage "Trusted.Runtime" "Scope" "Spawn", TrustedRuntimeScopeSpawn ],
                None,
                // The work is an unbounded W, not a callable type: no spelling to mark.
                fun _ ->
                    "module Trusted.Runtime; export struct Scope[E] { Capacity: usize; @trusted(runtime-scope-spawn) export func Spawn[T,W](change self, take work: W): i32 { trap; } } export func Main(): i32 { return 42; }"

        let authority =
            Ffi.grantTrusted true package (Map.ofList keys) "test receipt" |> Helpers.get

        let bind source =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule package None (Some authority) canonical (Helpers.semanticContext ())

        bind (header "must_drop func take") |> Helpers.get |> ignore

        match bind (header "func take"), kind with
        | Ok _, "runtime-scope-spawn" -> ()
        | Error diagnostics, "runtime-scope-spawn" ->
            failwithf "the runtime Scope.Spawn header lost its base shape: %A" diagnostics
        | Error diagnostics, _ -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM306")
        | Ok _, _ -> failwith $"an unmarked trusted {kind} header was admitted"

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "HIR"); Trait("Category", "MIR")>]
    member _.``thread boundary Send proofs are reauthenticated at HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context
        let package = "thread_outcome_send"

        let authority =
            Ffi.grantTrusted
                true
                package
                (Map.ofList
                    [ Ffi.trustedFunctionKey package "Trusted.Thread" "Spawn", TrustedRetainedCallbackStart
                      Ffi.trustedMemberKey package "Trusted.Thread" "ThreadHandle" "Join", TrustedRetainedCallbackFinish ])
                "test receipt"
            |> Helpers.get

        let source =
            "module Trusted.Thread; export union ThreadOutcome[T,E] { Completed(T), Failed(E), Panicked(i32), } export opaque ThreadHandle[T,E]: ThreadOutcome[T,E] { @trusted(retained-callback-finish) export func Join(take self): ThreadOutcome[T,E]; } type ThreadWork[T,E] = scoped must_drop func take(): T fails E; @move_only @must_drop @no_suspend export struct ThreadStartFailure[T,E] { Work: ThreadWork[T,E]; Error: i32; } @move_only @must_drop @no_suspend export union ThreadSpawn[T,E] { Started(ThreadHandle[T,E]), NotStarted(ThreadStartFailure[T,E]), } @trusted(retained-callback-start) export func Spawn[T,E](must_drop func take work(): T fails E, in storage: Allocator): ThreadSpawn[T,E]; struct Seed { Value: i32; } struct ThreadPayload { Value: i32; } struct ThreadFailure { Code: i32; } func RunThreadWork(seed: Seed): ThreadPayload fails ThreadFailure { fail ThreadFailure { Code: seed.Value }; } func Invoke(must_drop func take work(): ThreadPayload fails ThreadFailure): i32 fails ThreadFailure { return try work().Value; } func Recover(take failure: ThreadStartFailure[ThreadPayload,ThreadFailure]): i32 { return Invoke(take failure.Work) catch { _ => 0, }; } func ThreadExercise(in storage: Allocator): i32 fails ThreadFailure { let seed = Seed { Value: 7 }; return match Spawn([copy seed] || RunThreadWork(seed), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value.Value, .Failed(error) => fail error, .Panicked(_) => 0, }, .NotStarted(failure) => Recover(take failure), }; } export func Main(): i32 { return 42; }"

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindPackageModule package None (Some authority) None context
            |> Helpers.get

        let main = bound.Functions |> List.find (_.Name >> (=) "Main")
        let uncheckedHir = Hir.lower { Module = bound; Main = Some main }
        let hir = Hir.verify builtins uncheckedHir |> Helpers.get
        let generic = Pipeline.lower builtins hir

        for name, nonCopy in [ "ThreadPayload", false; "ThreadFailure", false; "Seed", false; "Seed", true ] do
            let mutable changedHir = false

            let forgedHir =
                { uncheckedHir with
                    Types =
                        uncheckedHir.Types
                        |> List.map (fun definition ->
                            if definition.Name = name then
                                changedHir <- true

                                { definition with
                                    NoSendRoot = not nonCopy
                                    MoveOnlyRoot = nonCopy }
                            else
                                definition) }

            Assert.True(changedHir)
            Assert.True(Hir.verify builtins forgedHir |> Result.isError)

            let mutable changedMir = false

            Assert.True(
                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun mir ->
                        { mir with
                            Types =
                                mir.Types
                                |> List.map (fun definition ->
                                    if definition.Name = name then
                                        changedMir <- true

                                        { definition with
                                            NoSendRoot = not nonCopy
                                            MoveOnlyRoot = nonCopy }
                                    else
                                        definition) })
                    generic
                |> Result.isError
            )

            Assert.True(changedMir)

        let cleanup, _ = SemanticContext.addCleanup bound.Context

        let unrelatedField =
            uncheckedHir.Types
            |> List.find (fun definition -> definition.Name = "ThreadFailure")
            |> _.Fields
            |> List.head
            |> _.FieldId

        for mutation in [ "field"; "index"; "payload"; "cleanup"; "look" ] do
            let mutable changedHir = 0

            let rec rewriteHir (value: HirExpression) =
                match value.Kind with
                | HirBinary(storage,
                            (HirRetainedCallbackStart _ as operation),
                            ({ Kind = HirClosedThunk(target, captures, result, failure) } as work)) ->
                    let captures =
                        captures
                        |> List.map (fun (field, capture) ->
                            match capture.Kind with
                            | HirPass(index, Take, false, None, nested) ->
                                changedHir <- changedHir + 1

                                let nested =
                                    if mutation = "payload" then
                                        { nested with
                                            Kind = HirBooleanConstant true
                                            Type = builtins.Bool }
                                    else
                                        nested

                                let field = if mutation = "field" then unrelatedField else field

                                field,
                                { capture with
                                    Kind =
                                        HirPass(
                                            (if mutation = "index" then index + 1 else index),
                                            (if mutation = "look" then Look else Take),
                                            false,
                                            (if mutation = "cleanup" then Some cleanup else None),
                                            nested
                                        ) }
                            | _ -> failwith "expected retained Copy capture")

                    { value with
                        Kind =
                            HirBinary(
                                storage,
                                operation,
                                { work with
                                    Kind = HirClosedThunk(target, captures, result, failure) }
                            ) }
                | HirMatch(subject, local, arms, result) ->
                    { value with
                        Kind = HirMatch(rewriteHir subject, local, arms, result) }
                | _ -> value

            let bodies =
                uncheckedHir.Bodies
                |> List.map (fun body ->
                    let statements =
                        body.Statements
                        |> List.map (function
                            | HirReturn(local, value, origin) -> HirReturn(local, rewriteHir value, origin)
                            | statement -> statement)

                    { body with Statements = statements })

            Assert.True(Hir.verify builtins { uncheckedHir with Bodies = bodies } |> Result.isError)
            Assert.Equal(1, changedHir)
            let mutable changedMir = 0

            let rewriteMir (value: MirValue) =
                match value.Kind with
                | MirBinary(storage,
                            (MirRetainedCallbackStart _ as operation),
                            ({ Kind = MirClosedThunk(target, captures, result, failure, environmentCleanup) } as work)) ->
                    let captures =
                        captures
                        |> List.map (fun (field, capture) ->
                            match capture.Kind with
                            | MirPass(index, Take, false, None, nested) ->
                                changedMir <- changedMir + 1

                                let nested =
                                    if mutation = "payload" then
                                        { nested with
                                            Kind = MirBooleanConstant true
                                            Type = builtins.Bool }
                                    else
                                        nested

                                let field = if mutation = "field" then unrelatedField else field

                                field,
                                { capture with
                                    Kind =
                                        MirPass(
                                            (if mutation = "index" then index + 1 else index),
                                            (if mutation = "look" then Look else Take),
                                            false,
                                            (if mutation = "cleanup" then Some cleanup else None),
                                            nested
                                        ) }
                            | _ -> failwith "expected retained Copy capture")

                    { value with
                        Kind =
                            MirBinary(
                                storage,
                                operation,
                                { work with
                                    Kind = MirClosedThunk(target, captures, result, failure, environmentCleanup) }
                            ) }
                | _ -> value

            let rewrite (mir: UncheckedMir) =
                let functions =
                    mir.Functions
                    |> List.map (fun function' ->
                        let blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                let instructions =
                                    block.Instructions
                                    |> List.map (function
                                        | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                            MirStoreLocal(local, rewriteMir value)
                                        | MirSnapshotLocal(local, value) -> MirSnapshotLocal(local, rewriteMir value)
                                        | MirEvaluate value -> MirEvaluate(rewriteMir value)
                                        | instruction -> instruction)

                                { block with
                                    Instructions = instructions })

                        { function' with Blocks = blocks })

                { mir with Functions = functions }

            Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic |> Result.isError)
            Assert.Equal(1, changedMir)

    [<Fact>]
    member _.``Manifest treaty verification authenticates declaration shape and header evidence``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-ffi-treaty-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let header = Path.Combine(root, "vendor", "basic.h")
        File.Copy(Path.Combine(repository, "tests", "fixtures", "ffi", "basic.h"), header)

        File.WriteAllText(
            header,
            File
                .ReadAllText(header)
                .Replace("#define BUK_FFI_BASIC_H", "#define BUK_FFI_BASIC_H\n#include <stddef.h>")
                .Replace("#endif", "const int *identity_slice(const int *values, size_t count);\n\n#endif")
        )

        let output = Path.Combine(root, "src", "Basic.buk")

        File.WriteAllText(
            output,
            "@link(basic) module Main; export extern unsafe func identity_slice(values: Ptr[C.Int], count: C.Size): Ptr[C.Int]; export func Rebuild(values: Span[C.Int]): usize { unsafe \"the treaty preserves this readable buffer and bounded extent\" { let returned = identity_slice(values.AsPointer(), C.Size.From(values.Count())); let rebuilt = Span.FromRaw(returned, values.Count()); return rebuilt.Count(); } } export func Main(): i32 { return 0; }\n"
        )

        let identity =
            File.ReadAllBytes header
            |> ContentHash.ofBytes
            |> ContentHash.value
            |> fun hash -> "sha256:" + hash

        let target = Target.admittedHost () |> Helpers.get
        let sdkName = if OperatingSystem.IsWindows() then "Kernel32.lib" else "c"

        File.WriteAllText(
            Path.Combine(root, "vendor", "basic.treaty.json"),
            $"""{{"schemaVersion":"buk.ffi-treaty.v1","symbol":"identity_slice","target":"{target.Triple}","facts":[{{"kind":"parameter-nullability","parameter":0,"value":"nonnull","evidence":{{"kind":"header","anchor":"basic","authority":"clang","identity":"{identity}"}}}},{{"kind":"result-nullability","value":"nonnull","evidence":{{"kind":"header","anchor":"basic","authority":"clang","identity":"{identity}"}}}},{{"kind":"result-ownership","value":"borrowed","evidence":{{"kind":"header","anchor":"basic","authority":"clang","identity":"{identity}"}}}},{{"kind":"borrowed-backing","value":"values","evidence":{{"kind":"treaty","anchor":"basic","authority":"audit","identity":"{identity}"}}}},{{"kind":"result-pointer-provenance","backing":0,"length":1,"evidence":{{"kind":"treaty","anchor":"basic","authority":"audit","identity":"{identity}"}}}},{{"kind":"blocking","value":"nonblocking","evidence":{{"kind":"header","anchor":"basic","authority":"clang","identity":"{identity}"}}}}]}}"""
        )

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            $"""[package]
name = "basic_raw"
kind = "executable"
root = "src"
entry = "src/Basic.buk"

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Main"]

[native.basic]
headers = ["vendor/basic.h"]
treaties = ["vendor/basic.treaty.json"]

[native.basic.targets."{target.Triple}"]
order = [{{ input = "system" }}]

[native.basic.targets."{target.Triple}".inputs.system]
kind = "system-library"
name = "{sdkName}"
"""
        )

        Service.grantResolvedAuthority manifest [ "basic_raw" ] |> Helpers.get |> ignore

        let verified = Service.verifyFfiTreaties manifest |> Helpers.get
        Assert.Contains("identity_slice\tbasic\tNonBlocking\tbasic.treaty.json", verified)
        Service.emitMir manifest |> Helpers.get |> ignore

        File.AppendAllText(header, "\n/* evidence changed */\n")

        // Changed native evidence invalidates the grant, so binding is refused up front with the
        // re-grant command instead of reaching the binder's missing-authority SEM236.
        match Service.verifyFfiTreaties manifest with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Id = "PRJ032"
                    && List.contains "basic_raw needs raw FFI authority" diagnostic.Notes
                    && diagnostic.Notes
                       |> List.exists (fun note -> note.StartsWith("existing grant", StringComparison.Ordinal))
            )
        | Error(InfrastructureFailure message) -> Assert.Contains("not authenticated", message)
        | value -> Assert.Fail($"expected forged evidence rejection, got {value}")

    [<Fact>]
    member _.``Projected raw FFI preserves authority and requires its native companion``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "@link(test) module Raw; export extern unsafe func answer(callback: extern(\"c\") unsafe func(C.Int): C.Int): C.Int; export func Marker(): i32 { return 0; }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let package = StableKey.create "raw_package" |> Helpers.get
        let nativeKey = StableKey.create "raw_package/native/test" |> Helpers.get
        let native = Projection.nativeCompanion [ nativeKey ]
        let signer, trust = ProjectionAuthority.createEphemeral ()

        let root =
            Path.Combine(Path.GetTempPath(), "buk-ffi-projection-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        let emit path companion =
            Projection.projectModule
                package
                "test"
                builtins
                bound
                hir
                (Helpers.contracts builtins hir)
                []
                None
                companion
            |> Result.bind (Projection.emit signer path)
            |> Helpers.get
            |> ignore

        let path = Path.Combine(root, "raw.bki")
        emit path (Some native)

        let verified =
            Projection.openBundle path
            |> Result.bind (Projection.authenticate trust package "test")
            |> Result.bind Projection.verify
            |> Helpers.get

        let contract =
            Projection.declarations verified
            |> List.find (fun declaration -> declaration.Name = "answer")

        match contract.Shape with
        | FunctionDeclaration({ Ffi = Some ffi } as callable) ->
            Assert.True(ffi.RawFfiAuthenticated)
            Assert.Equal("test", ffi.NativeDependency)
            Assert.True(callable.UnsafeCallerObligation)

            let callback =
                Projection.declarations verified
                |> List.find (fun declaration -> declaration.DeclarationKey = callable.Parameters.Head.TypeKey)

            match callback.Shape with
            | TypeDeclaration { Kind = CFunctionPointerContract(C, [ parameter ], result) } ->
                Assert.Equal(parameter, result)
            | _ -> Assert.Fail("expected projected C callback type")
        | _ -> Assert.Fail("expected projected FFI contract")

        let hostilePath = Path.Combine(root, "raw-without-native.bki")
        emit hostilePath None

        match
            Projection.openBundle hostilePath
            |> Result.bind (Projection.authenticate trust package "test")
            |> Result.bind Projection.verify
        with
        | Error(VerificationFailed problem) -> Assert.Contains("BKI240", problem)
        | value -> Assert.Fail($"expected missing native companion rejection, got {value}")

    [<Fact>]
    member _.``Generated header compiles and a C caller crosses both ABI directions``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; export extern unsafe func call_identity(): i32; @export(.C) export func Identity(value: C.Int): C.Int [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { unsafe \"C caller uses the generated header and linked Identity symbol\" { return call_identity(); } }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-roundtrip-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let cSource = Path.Combine(root, "caller.c")
        let cObject = Path.Combine(root, "caller.obj")
        let header = Path.Combine(root, "main.h")
        let executable = Path.Combine(root, "roundtrip.exe")
        let bukObjects = NativeObjects.write bukObject artifact.Objects
        File.WriteAllText(header, FfiHeader.generate program.Module |> Helpers.get)
        File.WriteAllText(cSource, "#include \"main.h\"\nint call_identity(void) { return Identity(42); }\n")

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                (Target.admittedHost () |> Helpers.get)
                (Helpers.nativeLinker ())
                (bukObjects @ [ cObject ])
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value

        run plan.LinkerPath plan.Arguments

        use childProcess =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.Equal(42, childProcess.ExitCode)

    [<Theory;
      InlineData("replacement");
      InlineData("fresh-projection");
      InlineData("nested-product");
      InlineData("nested-sum");
      InlineData("view-writes");
      InlineData("view-replace-resource");
      Trait("Category", "MemorySafety");
      Trait("Category", "Native");
      Trait("Category", "AggregateEdges")>]
    member _.``owner replacement and aggregate boundaries reclaim storage once``(scenario: string) =
        let program =
            """@link(test) module Main;
import Std.IO.{Reader};
import Std.IO.Buffered.{LineReader};

export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap];
export extern unsafe func allocation_count(): i32 [noalloc, no_panic, no_trap];
func Make(count: usize, in storage: Allocator): OwnedArray[u8] fails AllocError {
    var values = try List[u8].Create(count);
    while values.Count() < count { values.AddReserved(7); }
    return OwnedArray[u8].FromList(take values);
}
struct State { Bytes: OwnedArray[u8]; Filled: usize; }
union ReadError { Broken }
struct Script { Source: Span[u8]; Offset: usize; }
conform Script to Reader {
    type Error = ReadError;
    func Read(change self, change buffer: MutableSpan[u8]): usize fails ReadError {
        var count = self.Source.Count() - self.Offset;
        if count > buffer.Count() { count = buffer.Count(); }
        unsafe "count was bounded by both the source remainder and the destination count" {
            var index: usize = 0;
            while index < count {
                buffer.AsPointer().Offset(index).Write(self.Source.AsPointer().Offset(self.Offset + index).Read());
                index += 1;
            }
        }
        self.Offset += count;
        return count;
    }
}
func CheckLine(in storage: Allocator): bool {
    let text = "abcd\n";
    var input = Script { Source: text.AsBytes(), Offset: 0 };
    var lines = LineReader.Create(1) catch { _ => panic, };
    let allocationsBefore = unsafe "observe allocations after initial line buffer" { allocation_count() };
    let freesBefore = unsafe "observe frees after initial line buffer" { free_count() };
    let result = lines.ReadLine(change input) catch { _ => panic, };
    let length: usize = match result { .None => 0, .Some(line) => line.Count(), };
    let allocationsAfter = unsafe "observe line growth allocations" { allocation_count() };
    let freesAfter = unsafe "observe old line buffer reclamations" { free_count() };
    return length == 4 and allocationsAfter > allocationsBefore and allocationsAfter - allocationsBefore == freesAfter - freesBefore;
}
func GrowField(change state: State, in storage: Allocator): bool fails AllocError {
    let grown = try Make(2);
    let before = unsafe "observe field replacement" { free_count() };
    state.Bytes = grown;
    return unsafe "one old field owner was reclaimed" { free_count() - before == 1 };
}
func GrowParameter(change bytes: OwnedArray[u8], in storage: Allocator): bool fails AllocError {
    let grown = try Make(3);
    let before = unsafe "observe parameter replacement" { free_count() };
    bytes = grown;
    return unsafe "one old parameter owner was reclaimed" { free_count() - before == 1 };
}
func GrowWhole(change state: State, in storage: Allocator): bool fails AllocError {
    let filled = state.Filled;
    let grown = try Make(4);
    let before = unsafe "observe whole owner replacement" { free_count() };
    state = State { Bytes: take grown, Filled: filled };
    return unsafe "one old whole owner was reclaimed" { free_count() - before == 1 };
}
func Run(in storage: Allocator): i32 fails AllocError {
    var state = State { Bytes: try Make(1), Filled: 42 };
    let field = try GrowField(change state);
    let parameter = try GrowParameter(change state.Bytes);
    let whole = try GrowWhole(change state);
    let line = CheckLine();
    if field and parameter and whole and line and state.Filled == 42 and state.Bytes.Count() == 4 { return 42; }
    return 0;
}
func FailAfterReplacement(in storage: Allocator): i32 fails AllocError {
    var state = State { Bytes: try Make(1), Filled: 0 };
    let grown = try Make(2);
    let before = unsafe "observe replacement before allocation failure" { free_count() };
    state.Bytes = grown;
    let atAssignment = unsafe "old owner is reclaimed before failure" { free_count() };
    if atAssignment - before != 1 { return 1; }
    let ignored = try Make(5000);
    return 0;
}
export func Main(in storage: Allocator): i32 {
    let reclaimed = Run() catch { _ => 0, };
    let beforeFailure = unsafe "observe cleanup before typed failure" { free_count() };
    let failed = FailAfterReplacement() catch { _ => 42, };
    let afterFailure = unsafe "observe cleanup after typed failure" { free_count() };
    if reclaimed == 42 and failed == 42 and afterFailure - beforeFailure == 2 { return 42; }
    return 0;
}"""

        let program =
            if scenario = "replacement" then
                program
            else
                File.ReadAllText(
                    Path.Combine(
                        Helpers.repositoryRoot AppContext.BaseDirectory,
                        "tests",
                        "fixtures",
                        "ffi",
                        "aggregate-edges",
                        scenario + ".buk"
                    )
                )

        let root =
            Path.Combine(Path.GetTempPath(), "buk-owner-replace-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
        Helpers.copyStdPackage "Std.Kernel" (Path.Combine(root, "Std.Kernel"))
        Helpers.copyStdPackage "Std.Memory" (Path.Combine(root, "Std.Memory"))
        Helpers.copyStdPackage "Std.IO" (Path.Combine(root, "Std.IO"))
        Helpers.copyStdPackage "Std.IO.Buffered" (Path.Combine(root, "Std.IO.Buffered"))

        try
            let cSource = Path.Combine(root, "counter.c")

            let objectName =
                if OperatingSystem.IsWindows() then
                    "counter.obj"
                else
                    "counter.o"

            let cObject = Path.Combine(root, "vendor", objectName)
            File.WriteAllText(Path.Combine(root, "src", "main.buk"), program)

            File.WriteAllText(
                cSource,
                (if OperatingSystem.IsWindows() then
                     "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static unsigned char pool[4096]; static SIZE_T next; static int frees; static int allocations; void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; next = (next + 15) & ~(SIZE_T)15; if (next + bytes > sizeof(pool)) return (void*)0; void* result = pool + next; next += bytes; allocations += 1; return result; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; frees += 1; return 1; } int free_count(void) { return frees; } int allocation_count(void) { return allocations; } static int receivers; static int cleanups; static int trace; void mark_receiver(void) { receivers += 1; } int receiver_count(void) { return receivers; } void mark_cleanup(int value) { cleanups += 1; trace = trace * 100 + value; } int cleanup_count(void) { return cleanups; } int cleanup_trace(void) { return trace; }"
                 else
                     "typedef unsigned long size_t; static unsigned char pool[4096]; static size_t next; static int frees; static int allocations; void* malloc(size_t bytes) { next = (next + 15) & ~(size_t)15; if (next + bytes > sizeof(pool)) return (void*)0; void* result = pool + next; next += bytes; allocations += 1; return result; } void* realloc(void* value, size_t bytes) { (void)value; (void)bytes; return (void*)0; } void free(void* value) { (void)value; frees += 1; } int free_count(void) { return frees; } int allocation_count(void) { return allocations; } static int receivers; static int cleanups; static int trace; void mark_receiver(void) { receivers += 1; } int receiver_count(void) { return receivers; } void mark_cleanup(int value) { cleanups += 1; trace = trace * 100 + value; } int cleanup_count(void) { return cleanups; } int cleanup_trace(void) { return trace; }")
            )

            let run tool arguments =
                let start =
                    ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

                arguments |> List.iter start.ArgumentList.Add
                use child = Process.Start start
                let error = child.StandardError.ReadToEnd()
                child.WaitForExit()
                Assert.True(child.ExitCode = 0, error)

            run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)
            let target = Target.admittedHost () |> Helpers.get
            let manifest = Path.Combine(root, "buk.toml")

            File.WriteAllText(
                manifest,
                $"""[package]
name = "owner-replace-count"
kind = "executable"
root = "src"
entry = "src/main.buk"
[dependencies]
kernel = {{ path = "Std.Kernel" }}
memory = {{ path = "Std.Memory" }}
io = {{ path = "Std.IO" }}
buffered = {{ path = "Std.IO.Buffered" }}
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Main"]
[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.test.targets."{target.Triple}"]
order = [{{ input = "counter" }}]
[native.test.targets."{target.Triple}".inputs.counter]
kind = "object-file"
path = "vendor/{objectName}"
"""
            )

            Service.grantResolvedAuthority manifest [ "owner-replace-count"; "Buk.Std.Kernel"; "Buk.Std.Memory" ]
            |> Helpers.get
            |> ignore

            let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "SharedWeak"); Trait("Category", "Native")>]
    member _.``failed Shared allocation discharges its taken payload exactly once``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; export extern unsafe func mark_cleanup(): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func allocation_count(): i32 [noalloc, no_panic, no_trap]; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { unsafe \"the native counter observes this exact cleanup\" { mark_cleanup(); } return; } } func Run(in storage: Allocator): i32 fails AllocError { use resource = Resource { Value: 42 }; use owner = try Shared[Resource].Create(take resource); owner.Release(); return 0; } export func Main(in storage: Allocator): i32 { let failed = Run() catch { _ => 1, }; unsafe \"the linked failure injector and counters are this test's native boundary\" { if failed == 1 { if allocation_count() == 1 { if cleanup_count() == 1 { return 42; } } } return 0; } }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-shared-failure-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let bukObject = Path.Combine(root, "buk.obj")
            let cSource = Path.Combine(root, "failure.c")
            let cObject = Path.Combine(root, "failure.obj")
            let executable = Path.Combine(root, "failure.exe")
            let bukObjects = NativeObjects.write bukObject artifact.Objects

            File.WriteAllText(
                cSource,
                if OperatingSystem.IsWindows() then
                    "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static int allocations; static int cleanups; void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; (void)bytes; allocations += 1; return (void*)0; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 1; } void mark_cleanup(void) { cleanups += 1; } int cleanup_count(void) { return cleanups; } int allocation_count(void) { return allocations; }"
                else
                    "typedef unsigned long size_t; static int allocations; static int cleanups; void* malloc(size_t bytes) { (void)bytes; allocations += 1; return (void*)0; } void* realloc(void* value, size_t bytes) { (void)value; (void)bytes; return (void*)0; } void free(void* value) { (void)value; } void mark_cleanup(void) { cleanups += 1; } int cleanup_count(void) { return cleanups; } int allocation_count(void) { return allocations; }"
            )

            let run tool arguments =
                let start =
                    ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

                arguments |> List.iter start.ArgumentList.Add
                use child = Process.Start start
                let error = child.StandardError.ReadToEnd()
                child.WaitForExit()
                Assert.True(child.ExitCode = 0, error)

            run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

            let plan =
                Buk.Compiler.Service.createLinkPlanMany
                    (Target.admittedHost () |> Helpers.get)
                    (Helpers.nativeLinker ())
                    (bukObjects @ [ cObject ])
                    executable
                |> Buk.Compiler.Service.verifyLinkPlan
                |> Helpers.get
                |> LinkPlan.value

            run plan.LinkerPath plan.Arguments
            use child = Process.Start(ProcessStartInfo(executable, UseShellExecute = false))
            child.WaitForExit()
            Assert.Equal(42, child.ExitCode)
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``negated pattern cleanup retires selected and residual resources exactly once``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func cleanup_trace(): i32 [noalloc, no_panic, no_trap]; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { unsafe \"the native trace observes each exact cleanup\" { mark_cleanup(self.Value); } return; } } @must_drop opaque DropHidden { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { unsafe \"the native trace observes opaque cleanup\" { mark_cleanup(self.Value); } return; } } @must_drop opaque PairHidden { First: Resource; Second: Resource; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return match self { PairHidden { First: first, Second: second } => ClosePair(take first, take second), }; } } func ClosePair(take first: Resource, take second: Resource) [noalloc, no_panic, no_trap] { first.Close(); second.Close(); return; } union Choice { Left(Resource), Right(Resource) } union E { Bad } func Make(flag: bool): Choice { if flag { return Choice.Left(Resource { Value: 1 }); } return Choice.Right(Resource { Value: 2 }); } func ReturnPick(flag: bool): i32 { if Make(flag) is not .Left(resource) { return 0; } let result = resource.Value; resource.Close(); return result; } func FailPick(flag: bool): i32 fails E { if Make(flag) is not .Left(resource) { fail E.Bad; } let result = resource.Value; resource.Close(); return result; } func PanicPick(flag: bool): i32 { if Make(flag) is not .Left(resource) { panic; } let result = resource.Value; resource.Close(); return result; } func TrapPick(flag: bool): i32 { if Make(flag) is not .Left(resource) { trap; } let result = resource.Value; resource.Close(); return result; } func RefutablePick(): i32 { if Make(true) is not .Left(Resource { Value: 9 }) { return 0; } return 42; } func HiddenSuccess() { use hidden = DropHidden { Value: 3 }; } func HiddenFailure(): i32 fails E { use hidden = DropHidden { Value: 4 }; fail E.Bad; } func PairSuccess() { use first = Resource { Value: 5 }; use second = Resource { Value: 6 }; use pair = PairHidden { First: take first, Second: take second }; } func PairStagedFailure(): i32 fails E { use first = Resource { Value: 7 }; fail E.Bad; } export func Main(): i32 { let returned = ReturnPick(true) + ReturnPick(false); let failed = (FailPick(true) catch { _ => 0, }) + (FailPick(false) catch { _ => 0, }); let refutable = RefutablePick(); HiddenSuccess(); let ignored = HiddenFailure() catch { _ => 0, }; PairSuccess(); let stagedFailure = PairStagedFailure() catch { _ => 0, }; unsafe \"the linked trace distinguishes selected and residual cleanup\" { if returned == 1 and failed == 1 and refutable == 0 { if cleanup_count() == 10 and cleanup_trace() == 1212134567 { return 42; } } } return 0; }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-negated-cleanup-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let bukObject = Path.Combine(root, "cleanup.obj")
            let cSource = Path.Combine(root, "cleanup.c")
            let cObject = Path.Combine(root, "cleanup-c.obj")
            let executable = Path.Combine(root, "cleanup.exe")
            let bukObjects = NativeObjects.write bukObject artifact.Objects

            File.WriteAllText(
                cSource,
                "static int count; static int trace; void mark_cleanup(int value) { ++count; trace = trace * 10 + value; } int cleanup_count(void) { return count; } int cleanup_trace(void) { return trace; }"
            )

            let run tool arguments =
                let start =
                    ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

                arguments |> List.iter start.ArgumentList.Add
                use child = Process.Start start
                let error = child.StandardError.ReadToEnd()
                child.WaitForExit()
                Assert.True(child.ExitCode = 0, error)

            run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

            Buk.Compiler.Service.createLinkPlanMany
                (Target.admittedHost () |> Helpers.get)
                (Helpers.nativeLinker ())
                (bukObjects @ [ cObject ])
                executable
            |> Buk.Compiler.Service.verifyLinkPlan
            |> Helpers.get
            |> LinkPlan.value
            |> fun plan -> run plan.LinkerPath plan.Arguments

            use child = Process.Start(ProcessStartInfo(executable, UseShellExecute = false))
            child.WaitForExit()
            Assert.Equal(42, child.ExitCode)
        finally
            Directory.Delete(root, true)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``negated pattern cleanup covers panic and trap process boundaries``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let prefix =
            "@link(test) module Main; export extern unsafe func arm(mode: i32): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func mark_cleanup(value: i32): C.Void [noalloc, no_panic, no_trap]; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { unsafe \"the native trace observes each exact cleanup\" { mark_cleanup(self.Value); } return; } } @must_drop opaque Hidden { Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { unsafe \"the native trace observes opaque cleanup\" { mark_cleanup(self.Value); } return; } } func PanicHidden(): i32 { use hidden = Hidden { Value: 3 }; panic; } func TrapHidden(): i32 { use hidden = Hidden { Value: 3 }; trap; } func PanicStaged(): i32 { use first = Resource { Value: 7 }; use second = Resource { Value: 8 }; panic; } union Choice { Left(Resource), Right(Resource) } func Make(flag: bool): Choice { if flag { return Choice.Left(Resource { Value: 1 }); } return Choice.Right(Resource { Value: 2 }); } func PanicPick(flag: bool): i32 { if Make(flag) is not .Left(resource) { panic; } use selected = take resource; panic; } func TrapPick(flag: bool): i32 { if Make(flag) is not .Left(resource) { trap; } use selected = take resource; trap; }"

        let compile mainBody =
            (prefix + " export func Main(): i32 { " + mainBody + " }")
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-negated-exit-cleanup-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        try
            let cSource = Path.Combine(root, "cleanup.c")
            let cObject = Path.Combine(root, "cleanup-c.obj")

            File.WriteAllText(
                cSource,
                if OperatingSystem.IsWindows() then
                    "static int count; static int trace; static int mode; __declspec(dllimport) void ExitProcess(unsigned int); void arm(int value) { mode = value; } void mark_cleanup(int value) { ++count; trace = trace * 10 + value; if (mode == 1 && count == 1 && value == 1) { ExitProcess(42); } if (mode == 2) { ExitProcess(44); } if (mode == 3 && count == 1 && value == 2) { ExitProcess(43); } if (mode == 4 && count == 1 && value == 2) { ExitProcess(45); } if (mode == 5 && count == 1 && value == 3) { ExitProcess(46); } if (mode == 6 && count == 1 && value == 3) { ExitProcess(47); } if (mode == 7 && count == 2 && trace == 87) { ExitProcess(48); } }"
                else
                    "#include <stdlib.h>\nstatic int count; static int trace; static int mode; void arm(int value) { mode = value; } void mark_cleanup(int value) { ++count; trace = trace * 10 + value; if (mode == 1 && count == 1 && value == 1) { exit(42); } if (mode == 2) { exit(44); } if (mode == 3 && count == 1 && value == 2) { exit(43); } if (mode == 4 && count == 1 && value == 2) { exit(45); } if (mode == 5 && count == 1 && value == 3) { exit(46); } if (mode == 6 && count == 1 && value == 3) { exit(47); } if (mode == 7 && count == 2 && trace == 87) { exit(48); } }"
            )

            let run tool arguments =
                let start =
                    ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

                arguments |> List.iter start.ArgumentList.Add
                use child = Process.Start start
                let error = child.StandardError.ReadToEnd()
                child.WaitForExit()
                Assert.True(child.ExitCode = 0, error)

            run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

            let linkAndRun name (artifact: BackendArtifact) =
                let bukObject = Path.Combine(root, name + ".obj")
                let executable = Path.Combine(root, name + ".exe")
                let bukObjects = NativeObjects.write bukObject artifact.Objects

                let plan =
                    Buk.Compiler.Service.createLinkPlanMany
                        (Target.admittedHost () |> Helpers.get)
                        (Helpers.nativeLinker ())
                        (bukObjects @ [ cObject ])
                        executable
                    |> Buk.Compiler.Service.verifyLinkPlan
                    |> Helpers.get
                    |> LinkPlan.value

                run plan.LinkerPath plan.Arguments
                use child = Process.Start(ProcessStartInfo(executable, UseShellExecute = false))
                child.WaitForExit()
                child.ExitCode

            let panicExit =
                compile "unsafe \"arm the selected panic cleanup oracle\" { arm(1); } PanicPick(true); return 0;"
                |> linkAndRun "panic"

            Assert.Equal(42, panicExit)

            let trapExit =
                compile "unsafe \"arm the selected trap cleanup oracle\" { arm(2); } TrapPick(true); return 0;"
                |> linkAndRun "trap"

            Assert.NotEqual(0, trapExit)
            Assert.NotEqual(44, trapExit)

            let panicResidualExit =
                compile "unsafe \"arm the unmatched panic cleanup oracle\" { arm(3); } PanicPick(false); return 0;"
                |> linkAndRun "panic-residual"

            Assert.Equal(43, panicResidualExit)

            let trapResidualExit =
                compile "unsafe \"arm the unmatched trap cleanup oracle\" { arm(4); } TrapPick(false); return 0;"
                |> linkAndRun "trap-residual"

            Assert.Equal(45, trapResidualExit)

            let panicHiddenExit =
                compile "unsafe \"arm the inline opaque panic cleanup oracle\" { arm(5); } PanicHidden(); return 0;"
                |> linkAndRun "panic-hidden"

            Assert.Equal(46, panicHiddenExit)

            let trapHiddenExit =
                compile "unsafe \"arm the inline opaque Trap oracle\" { arm(6); } TrapHidden(); return 0;"
                |> linkAndRun "trap-hidden"

            Assert.NotEqual(47, trapHiddenExit)

            let panicStagedExit =
                compile "unsafe \"arm the staged panic cleanup oracle\" { arm(7); } PanicStaged(); return 0;"
                |> linkAndRun "panic-staged"

            Assert.Equal(48, panicStagedExit)
        finally
            Directory.Delete(root, true)

    [<Fact>]
    member _.``Native C aggregate return parameter and out storage share the verified ABI plan``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; @repr(C) struct Pair { Left: i32; Right: i32; } @repr(C) struct Triple { First: i32; Second: i32; Third: i32; } @repr(C) unsafe union Number { Integer(i64), Real(C.Double) } @repr(C, packed: 1) struct PackedValue { Tag: C.Char; Value: i32; } @repr(C) struct Nested { Inner: Pair; Tail: C.Long; } export extern unsafe func make_pair(): Pair; export extern unsafe func sum_pair(value: Pair): i32; export extern unsafe func make_triple(): Triple; export extern unsafe func sum_triple(value: Triple): i32; export extern unsafe func fill_value(output: Out[i32]): i32; export extern unsafe func check_scalars(long_value: C.Long, size_value: C.Size, float_value: C.Float, double_value: C.Double): i32; export extern unsafe func long_value(): C.Long; export extern unsafe func size_value(): C.Size; export extern unsafe func float_value(): C.Float; export extern unsafe func double_value(): C.Double; export extern unsafe func null_value(): NullableMutPtr[i32]; export extern unsafe func check_null(value: NullableMutPtr[i32]): i32; export extern unsafe func make_number(): Number; export extern unsafe func check_number(value: Number): i32; export extern unsafe func make_packed(): PackedValue; export extern unsafe func check_packed(value: PackedValue): i32; export extern unsafe func make_nested(): Nested; export extern unsafe func check_nested(value: Nested): i32; export extern unsafe func owner_open(): C.Size; export extern unsafe func owner_close(value: C.Size): C.Void [noalloc, no_panic, no_trap]; export extern unsafe func owner_close_count(): i32; @move_only @must_drop opaque ForeignOwner: C.Size { func Open(): ForeignOwner { unsafe \"the native function returns one owned test handle\" { return ForeignOwner { Value: owner_open() }; } } @cleanup func Close(take self) { unsafe \"the owner uniquely holds the native test handle\" { owner_close(self.Value); } } } func ExerciseOwner() { use owner = ForeignOwner.Open(); } export func Main(): i32 { ExerciseOwner(); unsafe \"compiled C definitions match the authenticated declarations and initialize output\" { let pair = make_pair(); let triple = make_triple(); let output = Out[i32].Create(); fill_value(output); let scalars = check_scalars(long_value(), size_value(), float_value(), double_value()); let nullable = check_null(null_value()); let number = check_number(make_number()); let packed = check_packed(make_packed()); let nested = check_nested(make_nested()); return sum_pair(pair) + sum_triple(triple) + output.Take() - 22 + scalars + nullable + number + packed + nested + owner_close_count() - 43; } }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-shapes-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let cSource = Path.Combine(root, "shapes.c")
        let cObject = Path.Combine(root, "shapes.obj")
        let executable = Path.Combine(root, "shapes.exe")
        let bukObjects = NativeObjects.write bukObject artifact.Objects

        File.WriteAllText(
            cSource,
            "#include <stddef.h>\nstruct Pair { int Left; int Right; };\nstruct Triple { int First; int Second; int Third; };\nunion Number { long long Integer; double Real; };\n#pragma pack(push, 1)\nstruct PackedValue { char Tag; int Value; };\n#pragma pack(pop)\nstruct Nested { struct Pair Inner; long Tail; };\nstatic int closes;\nstruct Pair make_pair(void) { struct Pair value = {10, 12}; return value; }\nint sum_pair(struct Pair value) { return value.Left + value.Right; }\nstruct Triple make_triple(void) { struct Triple value = {5, 7, 10}; return value; }\nint sum_triple(struct Triple value) { return value.First + value.Second + value.Third; }\nint fill_value(int *output) { *output = 20; return 0; }\nlong long_value(void) { return 17; }\nsize_t size_value(void) { return 23; }\nfloat float_value(void) { return 1.5f; }\ndouble double_value(void) { return 2.5; }\nint check_scalars(long a, size_t b, float c, double d) { return a == 17 && b == 23 && c == 1.5f && d == 2.5 ? 7 : 0; }\nint *null_value(void) { return 0; }\nint check_null(int *value) { return value == 0 ? 5 : 0; }\nunion Number make_number(void) { union Number value; value.Integer = 99; return value; }\nint check_number(union Number value) { return value.Integer == 99 ? 9 : 0; }\nstruct PackedValue make_packed(void) { struct PackedValue value = {3, 101}; return value; }\nint check_packed(struct PackedValue value) { return value.Tag == 3 && value.Value == 101 ? 11 : 0; }\nstruct Nested make_nested(void) { struct Nested value = {{4, 6}, 8}; return value; }\nint check_nested(struct Nested value) { return value.Inner.Left == 4 && value.Inner.Right == 6 && value.Tail == 8 ? 10 : 0; }\nsize_t owner_open(void) { return 1; }\nvoid owner_close(size_t value) { if (value == 1) ++closes; }\nint owner_close_count(void) { return closes; }\n"
        )

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

        Buk.Compiler.Service.createLinkPlanMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.nativeLinker ())
            (bukObjects @ [ cObject ])
            executable
        |> Buk.Compiler.Service.verifyLinkPlan
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan -> run plan.LinkerPath plan.Arguments

        use childProcess =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.Equal(42, childProcess.ExitCode)

    [<Fact; Trait("Category", "Native")>]
    member _.``Native C round trips the full width of every exact integer bridge``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        // u64/i8/i16 cross directly as fixed-width C values; C.ULongLong and C.SSize use
        // the compiler's exact bridge conversions on the way in and out.
        let program =
            "@link(test) module Main; export extern unsafe func echo_ull(value: C.ULongLong): C.ULongLong; export extern unsafe func echo_u64(value: u64): u64; export extern unsafe func echo_i8(value: i8): i8; export extern unsafe func echo_i16(value: i16): i16; export extern unsafe func echo_ssize(value: C.SSize): C.SSize; export func Main(): i32 { let maximum: u64 = 18446744073709551615; let low: i8 = -128; let short: i16 = -32768; let signed: isize = -9223372036854775808; unsafe \"the compiled C definitions echo their argument\" { if u64.From(echo_ull(C.ULongLong.From(maximum))) != maximum { return 1; } if echo_u64(maximum) != maximum { return 2; } if echo_i8(low) != low { return 3; } if echo_i16(short) != short { return 4; } if isize.From(echo_ssize(C.SSize.From(signed))) != signed { return 5; } } return 42; }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-integers-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let cSource = Path.Combine(root, "integers.c")
        let cObject = Path.Combine(root, "integers.obj")
        let executable = Path.Combine(root, "integers.exe")
        let bukObjects = NativeObjects.write bukObject artifact.Objects

        File.WriteAllText(
            cSource,
            "#include <stddef.h>\n#include <stdint.h>\nunsigned long long echo_ull(unsigned long long value) { return value == 18446744073709551615ULL ? value : 0; }\nuint64_t echo_u64(uint64_t value) { return value; }\nint8_t echo_i8(int8_t value) { return value; }\nint16_t echo_i16(int16_t value) { return value; }\nptrdiff_t echo_ssize(ptrdiff_t value) { return value; }\n"
        )

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

        Buk.Compiler.Service.createLinkPlanMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.nativeLinker ())
            (bukObjects @ [ cObject ])
            executable
        |> Buk.Compiler.Service.verifyLinkPlan
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan -> run plan.LinkerPath plan.Arguments

        use childProcess =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.Equal(42, childProcess.ExitCode)

    [<Fact>]
    member _.``C callers receive direct and indirect exported aggregates through generated headers``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; @repr(C, packed: 1) export struct PackedValue { Tag: C.Char; Value: i32; } @export(.C) export func PackedField(value: PackedValue): i32 [noalloc, no_panic, no_trap] { return value.Value; } @repr(C) export struct Pair { Left: i32; Right: i32; } @repr(C) export struct Triple { First: i32; Second: i32; Third: i32; } export extern unsafe func call_exports(): i32; @export(.C) export func MakePair(): Pair [noalloc, no_panic, no_trap] { return Pair { Left: 10, Right: 12 }; } @export(.C) export func MakeTriple(): Triple [noalloc, no_panic, no_trap] { return Triple { First: 5, Second: 7, Third: 10 }; } @export(.C) export func FirstOfTriple(value: Triple): i32 [noalloc, no_panic, no_trap] { return value.First; } export func Main(): i32 { unsafe \"the generated header fixes both aggregate export signatures\" { return call_exports(); } }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-export-shapes-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let header = Path.Combine(root, "main.h")
        let cSource = Path.Combine(root, "caller.c")
        let cObject = Path.Combine(root, "caller.obj")
        let executable = Path.Combine(root, "exports.exe")
        let bukObjects = NativeObjects.write bukObject artifact.Objects
        File.WriteAllText(header, FfiHeader.generate program.Module |> Helpers.get)

        File.WriteAllText(
            cSource,
            "#include \"main.h\"\nint call_exports(void) { PackedValue packed = {3, 20}; if (PackedField(packed) != 20) return 0; Pair pair = MakePair(); Triple triple = MakeTriple(); return pair.Left + pair.Right + triple.First + triple.Second + triple.Third + FirstOfTriple(triple) - 7; }\n"
        )

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

        Buk.Compiler.Service.createLinkPlanMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.nativeLinker ())
            (bukObjects @ [ cObject ])
            executable
        |> Buk.Compiler.Service.verifyLinkPlan
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan -> run plan.LinkerPath plan.Arguments

        use childProcess =
            Process.Start(ProcessStartInfo(executable, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.True(childProcess.ExitCode = 42, artifact.Inspection.Value.LlvmText)

    [<Fact>]
    member _.``Native C invokes an exact capture-free Buk callback``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let program =
            "@link(test) module Main; export extern unsafe func invoke_callback(callback: extern(\"c\") unsafe func(i32): i32, value: i32): i32; @export(.C) export func Identity(value: i32): i32 [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { unsafe \"the callback is capture-free and C invokes it synchronously\" { let callback: extern(\"c\") unsafe func(i32): i32 = Identity; return invoke_callback(callback, 42); } }"
            |> Helpers.parse
            |> bindFfiModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        Assert.Contains(program.Module.UnsafeOperations, fun operation -> operation.Category = ExternCallback)

        let artifact =
            program
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Helpers.get
            |> Abi.plan (Target.admittedHost () |> Helpers.get)
            |> Helpers.get
            |> Backend.emitInspectedObject Buk.Base.WorkerBudget.shared 1 None System.Threading.CancellationToken.None
            |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-c-callback-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        let bukObject = Path.Combine(root, "buk.obj")
        let cSource = Path.Combine(root, "callback.c")
        let cObject = Path.Combine(root, "callback.obj")
        let executable = Path.Combine(root, "callback.exe")
        let bukObjects = NativeObjects.write bukObject artifact.Objects
        File.WriteAllText(cSource, "int invoke_callback(int (*callback)(int), int value) { return callback(value); }\n")

        let run tool arguments =
            let start =
                ProcessStartInfo(tool, UseShellExecute = false, RedirectStandardError = true)

            arguments |> List.iter start.ArgumentList.Add
            use child = Process.Start start
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()
            Assert.True(child.ExitCode = 0, error)

        run (Helpers.nativeCCompiler ()) (Helpers.nativeCCompileArguments cSource cObject)

        Buk.Compiler.Service.createLinkPlanMany
            (Target.admittedHost () |> Helpers.get)
            (Helpers.nativeLinker ())
            (bukObjects @ [ cObject ])
            executable
        |> Buk.Compiler.Service.verifyLinkPlan
        |> Helpers.get
        |> LinkPlan.value
        |> fun plan -> run plan.LinkerPath plan.Arguments

        use child = Process.Start(ProcessStartInfo(executable, UseShellExecute = false))
        child.WaitForExit()
        Assert.True(child.ExitCode = 42, artifact.Inspection.Value.LlvmText)

    [<Fact>]
    member _.``C callback acquisition is reasoned unsafe and signature exact``() =
        let outside =
            "@link(test) module Main; export extern unsafe func Accept(callback: extern(\"c\") unsafe func(i32): i32): i32; @export(.C) export func Identity(value: i32): i32 [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { let callback: extern(\"c\") unsafe func(i32): i32 = Identity; return 0; }"
            |> Helpers.parse
            |> bindFfiModule (Helpers.semanticContext ())

        match outside with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM257")
        | Ok _ -> Assert.Fail("expected unsafe callback acquisition rejection")

        let mismatch =
            "@link(test) module Main; export extern unsafe func Accept(callback: extern(\"c\") unsafe func(i32): i32): i32; export func Identity(value: i32): i32 [noalloc, no_panic, no_trap] { return value; } export func Main(): i32 { unsafe \"the callback target is deliberately checked against the exact C signature\" { let callback: extern(\"c\") unsafe func(i32): i32 = Identity; return 0; } }"
            |> Helpers.parse
            |> bindFfiModule (Helpers.semanticContext ())

        match mismatch with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM261")
        | Ok _ -> Assert.Fail("expected callback signature rejection")

    [<Fact>]
    member _.``Authenticated source-free raw to wrapper to application chain builds``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-ffi-chain-" + Guid.NewGuid().ToString("N"))

        let rawRoot = Path.Combine(root, "raw")
        let safeRoot = Path.Combine(root, "safe")
        let appRoot = Path.Combine(root, "app")

        for directory in [ rawRoot; safeRoot; appRoot ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let target = Target.admittedHost () |> Helpers.get

        let symbol =
            if OperatingSystem.IsWindows() then
                "GetCurrentProcessId"
            else
                "getpid"

        let resultType = if OperatingSystem.IsWindows() then "C.UInt" else "i32"
        let sdkName = if OperatingSystem.IsWindows() then "Kernel32.lib" else "c"

        File.WriteAllText(
            Path.Combine(rawRoot, "src", "main.buk"),
            $"@link(system) module Basic.Raw; export extern unsafe func {symbol}(): {resultType}; export func Marker(): i32 {{ return 0; }}"
        )

        File.WriteAllText(
            Path.Combine(rawRoot, "buk.toml"),
            $"""[package]
name = "raw_pkg"
kind = "library"
root = "src"

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Raw"]

[native.system]

[native.system.targets."{target.Triple}"]
order = [{{ input = "system" }}]

[native.system.targets."{target.Triple}".inputs.system]
kind = "system-library"
name = "{sdkName}"
"""
        )

        File.WriteAllText(
            Path.Combine(safeRoot, "src", "main.buk"),
            $"module Basic.Safe; import Basic.Raw.{{{symbol}}}; export func ProcessId(): {resultType} {{ unsafe \"the process API is linked by the authenticated raw package\" {{ return {symbol}(); }} }}"
        )

        File.WriteAllText(
            Path.Combine(safeRoot, "buk.toml"),
            $"""[package]
name = "safe_pkg"
kind = "library"
root = "src"

[dependencies]
raw = {{ path = "../raw" }}

[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Basic.Safe"]
"""
        )

        File.WriteAllText(
            Path.Combine(appRoot, "src", "main.buk"),
            "module Main; import Basic.Safe.{ProcessId}; export func Main(): i32 { ProcessId(); return 0; }"
        )

        File.WriteAllText(
            Path.Combine(appRoot, "buk.toml"),
            $"""[package]
name = "ffi_app"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
safe = {{ path = "../safe" }}
"""
        )

        Service.grantResolvedAuthority (Path.Combine(appRoot, "buk.toml")) [ "raw_pkg"; "safe_pkg" ]
        |> Helpers.get
        |> ignore

        let artifact =
            Service.build (Path.Combine(appRoot, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        use childProcess =
            Process.Start(ProcessStartInfo(artifact.ExecutablePath, UseShellExecute = false))

        childProcess.WaitForExit()
        Assert.Equal(0, childProcess.ExitCode)

    [<Fact; Trait("Category", "MemorySafety"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generic Replace frees one old owner in-package and is SEM358 across packages``() =
        // BP-R263b: the cross-package cell (the consumer instantiates the imported template Write.Model.SwapSlot[T]) is
        // carried under BORROW-CLOSEOUT-002 C2 (BP-R235 NEW; census row
        // false-rejection/source-free-undescribed-template-own-backing): an imported template whose result is an
        // open-typed slot payload publishes no contract, so the instantiation is SEM358 at the call. The in-package
        // cell (the same SwapSlot[T] declared in the consumer) still returns one old owner for cleanup, from source
        // and source-free.
        let program =
            """module Main;
import Write.Model.{FreeCount, SwapSlot};
func Make(count: usize, in storage: Allocator): OwnedArray[u8] fails AllocError {
    var values = try List[u8].Create(count);
    while values.Count() < count { values.AddReserved(7); }
    return OwnedArray[u8].FromList(take values);
}
func SwapOnce(slot: MutView[OwnedArray[u8]], in storage: Allocator): usize fails AllocError {
    let next = try Make(3);
    let old = SwapSlot[OwnedArray[u8]](slot, take next);
    return old.Count();
}
func Run(in storage: Allocator): i32 fails AllocError {
    let first = try Make(2);
    var items: [OwnedArray[u8]; 1] = [take first];
    let slot = match items.GetMutChecked(0) { .Some(value) => value, .None => panic, };
    let before = FreeCount();
    let oldCount = try SwapOnce(slot);
    let after = FreeCount();
    if oldCount == 2 and after - before == 1 { return 42; }
    return 0;
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"""

        let app = Helpers.tempKernelSourcePackage program
        let root = Path.GetDirectoryName app
        let library = Path.Combine(root, "write")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(library, "vendor")) |> ignore
        let librarySource = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            librarySource,
            "@link(test) module Write.Model; export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap]; export func FreeCount(): i32 { return unsafe \"observe old owner cleanup through the native test boundary\" { free_count() }; } export func SwapSlot[T](slot: MutView[T], take next: T): T { return slot.Replace(take next); }"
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
name = "writemodel"
kind = "library"
root = "src"
[dependencies]
kernel = {{ path = "../Std.Kernel" }}
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Write.Model"]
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

        File.AppendAllText(manifest, "write = { path = \"../write\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "writemodel" ]
        |> Helpers.get
        |> ignore

        let mainSource = Path.Combine(app, "src", "main.buk")
        let crossPackage = File.ReadAllText mainSource

        match Service.build manifest (Path.Combine(app, "out-cross")) with
        | Error(PackageDiagnostics(_, diagnostics)) ->
            let diagnostic = Assert.Single diagnostics
            Assert.Equal("SEM358", diagnostic.Id)
            Assert.Contains("'Write.Model.SwapSlot'", diagnostic.Message)
            Assert.True(diagnostic.Range.IsSome)
            let range = diagnostic.Range.Value
            Assert.Equal("SwapSlot[OwnedArray[u8]](slot, take next)", crossPackage.Substring(range.Start, range.Length))
        | other -> failwithf "the cross-package SwapSlot instantiation is not the carried C2 SEM358: %A" other

        File.WriteAllText(
            mainSource,
            crossPackage.Replace(
                "import Write.Model.{FreeCount, SwapSlot};",
                "import Write.Model.{FreeCount}; func SwapSlot[T](slot: MutView[T], take next: T): T { return slot.Replace(take next); }"
            )
        )

        let output = Path.Combine(app, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let consumer = File.ReadAllText mainSource
        File.Delete librarySource
        File.Delete(Path.Combine(app, "src", "main.buk"))

        let bundle =
            [ StableKey.create "writemodel" |> Helpers.get, Path.Combine(output, "writemodel.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree
                target
                (SourceFileId.create 1)
                (System.Text.Encoding.UTF8.GetBytes consumer)
                bundle
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                [ cObject ]
                (Path.Combine(app, "source-free"))

        Assert.Equal(42, Helpers.run executable)
