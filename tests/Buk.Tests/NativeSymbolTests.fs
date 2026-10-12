// What this file is:
// Stable native symbol tests (PERF-IDENTITY-001 T4.6, decision CS-NATIVE2 symbol half).
// `NativeSymbolTests` is one xUnit collection in the backend domain.
// What it does:
// Inserts a declaration into one module and checks that every other private symbol, helper
// and literal keeps its name and body (LLVM module and COFF object symbol tables), forces two
// functions onto one symbol and checks the deterministic CGN010 failure, links one text literal
// defined by a library and its executable through an exactmatch COMDAT and runs the program,
// checks the per-target COMDAT selection (exactmatch on COFF, any on ELF), and checks over every
// Std library that the function keys HIR lowering records equal the keys projection publishes,
// per function, and that no two functions share one HIR key.
// Why and how:
// Private names derive from stable keys and content (NativeSymbols), never from dense IDs or
// counters, so an edit of one module must not rename anything in another one. The tests build
// real packages through Service and read names back from the emitted LLVM text and objects.
namespace Buk.Tests

open System
open System.IO
open System.Text
open System.Text.RegularExpressions
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

module internal NativeSymbolFixture =
    // Writes `text` at `relative` under `root`.
    let write (root: string) (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    /// The names of a COFF object's symbol table (short names inline, long names from the string
    /// table), auxiliary records skipped.
    let coffSymbols (path: string) =
        let bytes = File.ReadAllBytes path
        let pointer = BitConverter.ToInt32(bytes, 8)
        let count = BitConverter.ToInt32(bytes, 12)
        let strings = pointer + count * 18

        let rec read index names =
            if index >= count then
                List.rev names
            else
                let offset = pointer + index * 18

                let name =
                    if BitConverter.ToInt32(bytes, offset) = 0 then
                        let start = strings + BitConverter.ToInt32(bytes, offset + 4)
                        let finish = Array.IndexOf(bytes, 0uy, start)
                        Encoding.UTF8.GetString(bytes, start, finish - start)
                    else
                        Encoding.UTF8.GetString(bytes, offset, 8).TrimEnd(char 0)

                read (index + 1 + int bytes[offset + 17]) (name :: names)

        read 0 []

    let private generatedName =
        Regex(@"@(__buk_[0-9a-f]{8}_[0-9a-f]{64}|__buk_helper_[0-9a-f]{64}|__buk_lit_[0-9a-f]{64})\b")

    // Named LLVM struct types carry dense IDs by design (R41: not symbols), and LLVM value names
    // carry MIR local and value IDs (function-local only after MIRID's renumbering, T4.5): bodies are
    // compared without both.
    let private denseTypeName = Regex(@"%buk_[a-z_]+?_\d+\b")
    let private denseLocalName = Regex(@"%(?!buk_)([a-z_]+?)_\d+\b")

    /// Every generated private definition of an LLVM module by name, with its body text.
    let definitions (llvm: string) =
        Regex.Matches(
            llvm,
            @"^(define [^\n]*?@(__buk_[^\s(]+)\([^\n]*\{.*?^\}|@(__buk_(?:lit|helper)_[0-9a-f]{64}) = [^\n]*)$",
            RegexOptions.Multiline ||| RegexOptions.Singleline
        )
        |> Seq.map (fun found ->
            let name =
                if found.Groups[2].Success then
                    found.Groups[2].Value
                else
                    found.Groups[3].Value

            name, denseLocalName.Replace(denseTypeName.Replace(found.Groups[1].Value, "%buk_type"), "%$1"))
        |> Map.ofSeq

    let generatedNames (llvm: string) =
        generatedName.Matches llvm |> Seq.map _.Groups[1].Value |> Set.ofSeq

type NativeSymbolTests() =
    [<Fact; Trait("Slice", "backend"); Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``inserting a declaration in one module renames nothing else``() =
        let root = Helpers.testArtifactRoot "native-symbols-insertion"
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        NativeSymbolFixture.write
            root
            "buk.toml"
            $"[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nruntime = {{ path = \"{runtime}\" }}\n"

        let main inserted =
            "module Main;\n\nimport App.Abel.{Abel};\nimport App.Zed.{Zed};\n\n"
            + inserted
            + "func Local(x: i32): i32 { return x + 1; }\n\nexport func Main(in storage: Allocator): i32 { return Local(Zed(in: storage)) + 1 + Abel(); }\n"

        // The first observed module: functions, a generic instance, a text literal, a function
        // value (its keyed callable adapter), a repeat constant (an owner-named per-site helper),
        // a capturing closure, a defer and a generative application (`RuntimeHost.Run`, its
        // domain and the closures it runs), all bound after the module that changes, so their
        // dense IDs and package-space offsets move (closure, defer and domain keys follow their
        // declarations under ID1, R85 F3).
        let zed =
            "module App.Zed;\n\nimport Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost};\n\nfunc Pick[T](take a: T, take b: T): T { return a; }\nfunc Twice(x: i32): i32 { return x + x; }\nfunc Length(s: StringView): i32 { return i32.Truncate(s.ByteLength()); }\nfunc Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 4096) catch { _ => trap, }; }\nfunc Serve[C](runtime: Runtime[C]): i32 { await runtime.Yield(); return 0; }\nfunc Deferred(change out: i32): i32 { var v: i32 = 4; defer { out = v; } v = 5; return 0; }\ninternal func Zed(in storage: Allocator): i32 { let f: func(i32): i32 = Twice; let r: [i32; 70] = [5; 70]; let k: i32 = 1; let c: func(i32): i32 = |x| x + k; var o: i32 = 0; let d = Deferred(change o); let g = RuntimeHost.Run[_,i32,i32](Config(), |runtime| await Serve(runtime), in: storage) catch { _ => 0, }; return f(Pick[i32](20, 1)) + Length(\"zz\") - 2 + r[2] - 5 + c(0) - 1 + d + o - 5 + g; }\n"

        // The second observed module: a capturing closure (its body, callable thunk and
        // environment cleanup helpers) and a repeat constant; its source precedes `main.buk` in
        // package space.
        let abel =
            "module App.Abel;\n\ninternal func Abel(): i32 { let k: i32 = 3; let f: func(i32): i32 = |x| x + k; let a: [i32; 80] = [7; 80]; return f(a[1]) - 10; }\n"

        NativeSymbolFixture.write root "src/zed.buk" zed
        NativeSymbolFixture.write root "src/abel.buk" abel

        let compile inserted =
            NativeSymbolFixture.write root "src/main.buk" (main inserted)
            let manifest = Path.Combine(root, "buk.toml")

            Service.grantResolvedAuthority manifest Helpers.runtimeAuthorityPackages
            |> Helpers.get
            |> ignore

            let llvm = Service.emitLlvm manifest |> Helpers.get
            let output = Path.Combine(root, "out-" + string (inserted.Length))
            let artifact = Service.build manifest output |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            let objects =
                Directory.GetFiles(output, "*.obj", SearchOption.AllDirectories)
                |> Seq.collect NativeSymbolFixture.coffSymbols
                |> Set.ofSeq

            llvm, objects

        let beforeLlvm, beforeObjects = compile ""

        let afterLlvm, afterObjects =
            compile
                "func Inserted(x: i32): i32 { let g: func(i32): i32 = Local; let m: i32 = 2; let h: func(i32): i32 = |y| y * m; let b: [i32; 66] = [9; 66]; let text: StringView = \"inserted\"; var w: i32 = 0; defer { w = 1; } return g(h(x)) + b[0] + i32.Truncate(text.ByteLength()); }\n\n"

        let before = NativeSymbolFixture.definitions beforeLlvm
        let after = NativeSymbolFixture.definitions afterLlvm
        Assert.NotEmpty before

        // Repeats over 64 elements are copied from an owner-named constant (RA1, R41). The
        // observed repeat constants exist before the insertion, and the inserted function
        // adds its own closure helpers and repeat constant.
        let repeat (llvm: string) (length: int) =
            Regex.IsMatch(
                llvm,
                $@"^@__buk_helper_[0-9a-f]{{64}} = private[^\n]*\[{length} x i32\]",
                RegexOptions.Multiline
            )

        Assert.True(repeat beforeLlvm 80 && repeat beforeLlvm 70, "an observed repeat constant is missing")
        Assert.False(repeat beforeLlvm 66)
        Assert.True(repeat afterLlvm 66, "the inserted repeat constant is missing")

        // Zed's functions are named by their keys, whatever their dense IDs.
        let zedKey name =
            NativeSymbols.privateFunction
                "app"
                (FunctionKeys.declared (StableKey.create $"app/App.Zed/function/{name}" |> Helpers.get))

        for name in [ "Twice"; "Length"; "Deferred"; "Zed" ] do
            Assert.Contains(zedKey name, before.Keys)

        // Zed's closure and Deferred's defer are keyed below their declarations (ID1).
        let generatedKey text =
            NativeSymbols.privateFunction "app" (FunctionKeys.declared (StableKey.create text |> Helpers.get))

        for key in
            [ "app/App.Zed/function/Zed/closure/0"
              "app/App.Zed/function/Deferred/defer/0" ] do
            Assert.Contains(generatedKey key, before.Keys)

        // Every definition keeps its name and its body; the insertion only adds.
        for KeyValue(name, body) in before do
            match Map.tryFind name after with
            | Some current -> Assert.Equal(body, current)
            | None -> failwith $"{name} disappeared after an unrelated insertion"

        Assert.True(after.Count > before.Count)
        Assert.True(Set.isSubset beforeObjects afterObjects, "an object symbol disappeared")

        Assert.True(
            Set.isSubset (NativeSymbolFixture.generatedNames beforeLlvm) (NativeSymbolFixture.generatedNames afterLlvm),
            "a generated name disappeared"
        )

    // R85 F2: before ID1 a closure or defer was keyed `<module>/function/closure_at_<offset>`
    // (`defer_at_<offset>`), the key of a user function of that name. User functions with those
    // names, at the offsets of the real closure and defer (and their neighbours), build and run.
    [<Fact; Trait("Slice", "backend"); Trait("Category", "LLVM"); Trait("Category", "Native")>]
    member _.``user functions named like former closure and defer keys build beside them``() =
        let head =
            "module Main;\nfunc Run(change out: i32): i32 { var v: i32 = 40; defer { out = v; } let k: i32 = 2; let add: func(i32): i32 = |x| x + k; return add(0); }\n"

        let closure = head.IndexOf("|x|", StringComparison.Ordinal)
        let defer = head.IndexOf("defer", StringComparison.Ordinal)

        let users =
            [ for offset in closure - 3 .. closure + 3 -> $"closure_at_{offset}"
              for offset in defer - 3 .. defer + 3 -> $"defer_at_{offset}" ]
            |> List.map (fun name -> $"func {name}(): i32 {{ return 0; }}\n")
            |> String.concat ""

        let calls =
            [ for offset in closure - 3 .. closure + 3 -> $" + closure_at_{offset}()"
              for offset in defer - 3 .. defer + 3 -> $" + defer_at_{offset}()" ]
            |> String.concat ""

        let root =
            Helpers.tempSourcePackage (
                head
                + users
                + $"export func Main(): i32 {{ var o: i32 = 0; let r = Run(change o); return o + r{calls}; }}\n"
            )

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Slice", "backend"); Trait("Category", "LLVM")>]
    member _.``two functions with one stable key fail with one deterministic invariant``() =
        let key text =
            FunctionKeys.declared (StableKey.create text |> Helpers.get)

        let shared = key "app/Main/function/Shared"
        let first = FunctionId.create 7
        let second = FunctionId.create 3

        let table functions =
            NativeSymbols.functionTable "app" Map.empty functions

        let forward =
            table
                [ first, shared
                  second, shared
                  FunctionId.create 9, key "app/Main/function/Other" ]

        let reversed = table [ second, shared; first, shared ]
        let symbol = NativeSymbols.privateFunction "app" shared

        let expected =
            $"CGN010 functions 'app/Main/function/Shared' and 'app/Main/function/Shared' share the native symbol '{symbol}'"

        Assert.Equal(Error expected, forward)
        Assert.Equal(Error expected, reversed)

        // An exported name that collides with a private symbol is the same invariant.
        let collision =
            NativeSymbols.functionTable
                "app"
                (Map.ofList [ first, symbol ])
                [ first, key "app/Main/function/Exported"; second, shared ]

        match collision with
        | Error problem ->
            Assert.StartsWith("CGN010 functions 'app/Main/function/Exported' and 'app/Main/function/Shared'", problem)
        | Ok _ -> failwith "a duplicate native symbol was admitted"

        // Distinct keys give distinct symbols in the full SHA-256 namespace.
        match table [ first, shared; second, key "app/Main/function/Other" ] with
        | Ok symbols -> Assert.Equal(2, symbols |> Map.values |> Seq.distinct |> Seq.length)
        | Error problem -> failwith problem

    [<Fact; Trait("Slice", "backend"); Trait("Category", "Native")>]
    member _.``a text literal of a library and its executable links as one exactmatch COMDAT``() =
        let root = Helpers.testArtifactRoot "native-symbols-literal"

        NativeSymbolFixture.write
            root
            "lib/buk.toml"
            "[package]\nname = \"lib\"\nversion = \"1.0.0\"\nkind = \"library\"\nroot = \"src\"\n"

        NativeSymbolFixture.write
            root
            "lib/src/lib.buk"
            "module Lib;\n\nexport func Greeting(): StringView { return \"shared literal\"; }\n"

        NativeSymbolFixture.write
            root
            "app/buk.toml"
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib = { path = \"../lib\", version = \"1.0.0\" }\n"

        NativeSymbolFixture.write
            root
            "app/src/main.buk"
            "module Main;\n\nimport Lib.{Greeting};\n\nexport func Main(): i32 { let local: StringView = \"shared literal\"; let shared = Greeting(); if local.ByteLength() == shared.ByteLength() { return 42; } return 1; }\n"

        let output = Path.Combine(root, "out")

        let artifact =
            Service.build (Path.Combine(root, "app", "buk.toml")) output |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let literalSymbols path =
            NativeSymbolFixture.coffSymbols path
            |> List.filter (fun name -> name.StartsWith("__buk_lit_", StringComparison.Ordinal))
            |> Set.ofList

        let objects = Directory.GetFiles(output, "*.obj", SearchOption.AllDirectories)

        let library =
            objects
            |> Array.find (fun path -> Path.GetFileName(path).StartsWith("lib", StringComparison.OrdinalIgnoreCase))

        let application = objects |> Array.find (fun path -> path <> library)

        // Both objects define the one content-named literal; the linker keeps one copy.
        Assert.NotEmpty(Set.intersect (literalSymbols library) (literalSymbols application))

    [<Fact; Trait("Slice", "backend"); Trait("Category", "LLVM")>]
    member _.``literal COMDAT selection follows the target object format``() =
        let windows = Target.resolve "x86_64-pc-windows-msvc" |> Helpers.get
        let linux = Target.resolve "x86_64-unknown-linux-gnu" |> Helpers.get
        Assert.Equal(ExactMatchSelection, NativeSymbols.literalComdatSelection windows)
        Assert.Equal(AnySelection, NativeSymbols.literalComdatSelection linux)

        let ready =
            Helpers.codegenReadySource
                "module Main; func Length(s: StringView): usize { return s.ByteLength(); } export func Main(): i32 { return i32.Truncate(Length(\"elf text\")); }"

        let render target =
            ready
            |> Abi.plan target
            |> Helpers.get
            |> Backend.render Buk.Base.WorkerBudget.shared System.Threading.CancellationToken.None
            |> Helpers.get

        Assert.Matches(@"\$__buk_lit_[0-9a-f]{64} = comdat any", render linux)
        Assert.Matches(@"\$__buk_lit_[0-9a-f]{64} = comdat exactmatch", render windows)

        Assert.True(
            ready
            |> Abi.plan linux
            |> Helpers.get
            |> Backend.emitObject Buk.Base.WorkerBudget.shared System.Threading.CancellationToken.None
            |> Result.isOk
        )

/// HIR-side function keys (FunctionKeys.localKeys over the binder's recorded keys) equal the
/// keys projection publishes for the same functions (FunctionKeys over projection's prepared
/// keys), over every Std library (ruling R38: the moved rule is exact; R50: one package segment).
type FunctionKeyParityTests() =
    static member StdPackages: obj array seq =
        Directory.GetDirectories(Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib"), "Std.*")
        |> Array.filter (fun directory -> File.Exists(Path.Combine(directory, "buk.toml")))
        |> Array.map Path.GetFileName
        |> Array.sortWith (fun left right -> String.CompareOrdinal(left, right))
        |> Seq.map (fun name -> [| box name |])

    [<Fact; Trait("Slice", "backend"); Trait("Category", "HIR")>]
    member _.``complete function key transport refuses conflicting owners in either order``() =
        let functionId = FunctionId.create 101

        let declared text =
            StableKey.create text |> Helpers.get |> FunctionKeys.declared

        let first = declared "Library.First/Model/Value"
        let second = declared "Library.Second/Model/Value"
        let original = Map.ofList [ functionId, first ]

        Assert.Equal<Map<FunctionId, FunctionKey>>(
            original,
            FunctionKeys.withFunctionKeys [ functionId, first; functionId, first ] original
        )

        for left, right in [ first, second; second, first ] do
            let failure =
                Assert.Throws<InvalidOperationException>(fun () ->
                    FunctionKeys.withFunctionKeys [ functionId, left; functionId, right ] Map.empty
                    |> ignore)

            Assert.Equal("BKI216 one function identity has conflicting stable keys", failure.Message)

        Assert.Equal(first, original[functionId])

    [<Theory;
      MemberData(nameof FunctionKeyParityTests.StdPackages);
      Trait("Slice", "backend");
      Trait("Category", "Projection")>]
    member _.``HIR function keys equal projection's function keys``(package: string) =
        Helpers.withArtifactRoot ("function-key-parity-" + package.ToLowerInvariant()) (fun root ->
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            // The Std packages keep their sibling layout (relative dependency paths).
            for directory in Directory.GetDirectories(Path.Combine(repository, "lib")) do
                if File.Exists(Path.Combine(directory, "buk.toml")) then
                    Helpers.copyStdPackage
                        (Path.GetFileName directory)
                        (Path.Combine(root, Path.GetFileName directory))

            let manifest = Path.Combine(root, package, "buk.toml")

            match Corpus.grantedPackages [ package ] with
            | [] -> ()
            | packages -> Service.grantResolvedAuthority manifest packages |> Helpers.get |> ignore

            let session, _ = PackageCompilation.createSession manifest |> Helpers.get
            let bound = session.BindModule() |> Helpers.get
            let projection = session.PublicProjection() |> Helpers.get

            // One package segment: the binder's identity package is projection's package key.
            Assert.Equal(StableKey.value projection.Package, bound.IdentityPackage)

            let hir = Hir.lower { Module = bound; Main = None }

            Assert.Equal<Map<FunctionId, FunctionKey>>(FunctionKeys.programFunctionKeys bound, hir.StableFunctionKeys)

            for body in hir.Bodies @ (hir.FunctionTemplates |> List.map _.Body) do
                Assert.Equal(body.StableKey, hir.StableFunctionKeys[body.FunctionId])

            for imported in bound.ImportedFunctions @ bound.ImportedFunctionTemplates do
                Assert.Equal(
                    FunctionKeys.declared (StableKey.create imported.DeclarationKey |> Helpers.get),
                    hir.StableFunctionKeys[imported.FunctionId]
                )

            // The keys HIR lowering records on every body (HirBody.StableKey).
            let hirKeys =
                FunctionKeys.localKeys bound
                |> Map.values
                |> Seq.filter (fun key -> key.Arguments.IsEmpty)
                |> Seq.map _.Declaration
                |> Set.ofSeq

            // Every projected function with a body (local externs are imported declarations,
            // keyed by projection alone) and every explicit conformance member the package binds.
            let projected =
                (projection.Declarations
                 |> List.choose (fun declaration ->
                     match declaration.Shape with
                     | FunctionDeclaration _ when not ((StableKey.value declaration.DeclarationKey).Contains "/ffi/") ->
                         Some declaration.DeclarationKey
                     | _ -> None))
                @ (projection.Conformances
                   |> List.collect (fun conformance ->
                       conformance.MemberBindings
                       |> List.filter (fun binding -> binding.Kind = ExplicitFulfillment)
                       |> List.map _.Target))
                // A binding may name an imported function (another package's default).
                |> List.filter (fun key ->
                    (StableKey.value key)
                        .StartsWith(StableKey.value projection.Package + "/", StringComparison.Ordinal))

            let missing = projected |> List.filter (fun key -> not (hirKeys.Contains key))
            Assert.True(missing.IsEmpty, $"{package}: projected keys without a HIR body key: %A{missing}")

            // Per function: projection's emitted symbol of every bound function that is not a C
            // export is codeSymbol(projection's key), so the HIR key of that FunctionId must give
            // the same symbol (a swap of two keys or a key on the wrong body fails here).
            let localKeys = FunctionKeys.localKeys bound
            let symbols = session.PublicProjectionSymbols() |> Helpers.get

            let exported =
                bound.Functions
                |> List.filter _.CExported
                |> List.map _.FunctionId
                |> Set.ofList

            // A package of re-exports alone (Std.IO) binds no function and emits no symbol.
            Assert.Equal(bound.Functions.IsEmpty, symbols.IsEmpty)

            let mismatched =
                symbols
                |> Map.toList
                |> List.filter (fun (functionId, _) -> not (exported.Contains functionId))
                |> List.choose (fun (functionId, symbol) ->
                    match Map.tryFind functionId localKeys with
                    | Some key when key.Arguments.IsEmpty && Projection.codeSymbol key.Declaration = symbol -> None
                    | key -> Some(FunctionId.value functionId, symbol, key |> Option.map FunctionKeys.text))

            Assert.True(mismatched.IsEmpty, $"{package}: HIR keys differ from projection's: %A{mismatched}")

            // HIR keys are injective: no two bodies share one key.
            let shared =
                localKeys
                |> Map.toList
                |> List.groupBy (snd >> FunctionKeys.text)
                |> List.filter (fun (_, entries) -> entries.Length > 1)
                |> List.map fst

            Assert.True(shared.IsEmpty, $"{package}: one HIR key names several functions: %A{shared}"))
