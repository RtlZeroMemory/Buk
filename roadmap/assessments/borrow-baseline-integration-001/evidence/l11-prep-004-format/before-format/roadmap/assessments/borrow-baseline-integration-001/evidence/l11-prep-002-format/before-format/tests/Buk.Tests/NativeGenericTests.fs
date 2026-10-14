// What this file is:
// Native-domain executable Buk tests. `NativeGenericTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs host programs plus published consumers.
// Why and how:
// Separate collections keep native work parallel without sharing artifact directories. Class-level Slice traits select product filters without replacing Category traits.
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
type NativeGenericTests() =

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``canonical generic attempt survives source deletion and Result shadowing``(imported: bool) =
        let shadow =
            if imported then
                "import User.{Result};"
            else
                "struct Result { Count: i32; }"

        let source =
            $"module Main; import Outcomes.{{Read}}; {shadow} export func Main(): i32 {{ let own: Result = Result {{ Count: 0 }}; if own.Count != 0 {{ return 1; }} return match Read(7) {{ .Ok(value) => value, .Err(_) => 2, }}; }}"

        let app = Helpers.tempKernelSourcePackage source
        let root = Path.GetDirectoryName app
        let library = Path.Combine(root, "outcomes")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let producer = Path.Combine(library, "src", "outcomes.buk")
        let user = Path.Combine(library, "src", "user.buk")

        File.WriteAllText(
            producer,
            "module Outcomes; export enum Error { Bad } func Answer[T](marker: T): i32 fails Error { marker; return 42; } export func Read[T](marker: T): Result[i32, Error] { return attempt Answer(marker); }"
        )

        File.WriteAllText(user, "module User; export struct Result { Count: i32; }")

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"outcomes\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(app, "buk.toml")
        File.AppendAllText(manifest, "outcomes = { path = \"../outcomes\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // A Result spelling that resolves to another declaration is never redundant.
        let report = Service.semanticReport "check" manifest |> Helpers.get
        Assert.DoesNotContain(report.Fixes, fun fix -> fix.Id = "CAN011")

        for path in
            [ producer; user; Path.Combine(app, "src", "main.buk") ]
            @ Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel")) do
            File.Delete path
            Assert.False(File.Exists path)

        let dependencies =
            [ StableKey.create "outcomes" |> Helpers.get, Path.Combine(output, "outcomes.bki"), true
              StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        let consumer = source.Replace("Read(7)", "Read(false)")

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 925)
                (Encoding.UTF8.GetBytes consumer)
                dependencies
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)
        Assert.DoesNotContain(compiled.Bound.CanonicalFixCandidates, fun fix -> fix.Id = "CAN011")

        // A source-free consumer gets the same identity-proved repair as a source one:
        // only the redundant member goes, the user Result spelling stays.
        let redundant =
            consumer.Replace("module Main;", "module Main; import Std.Kernel.{Option};")

        let repaired =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 927)
                (Encoding.UTF8.GetBytes redundant)
                dependencies
            |> Helpers.get

        let fix =
            repaired.Bound.CanonicalFixCandidates
            |> List.filter (fun fix -> fix.Id = "CAN011")
            |> Assert.Single

        Assert.Equal("", fix.Replacement)
        Assert.Equal("import Std.Kernel.{Option};", redundant.Substring(fix.Range.Start, fix.Range.Length))

        let mismatch =
            consumer.Replace("return match Read(false)", "let wrong: Result = Read(false); return match Read(false)")

        match
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 926)
                (Encoding.UTF8.GetBytes mismatch)
                dependencies
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            // The mismatch names both identities: the canonical one and the user's.
            let user = if imported then "package 'outcomes'" else "module Main"

            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Message.Contains($"expected 'Result' ({user})")
                    && diagnostic.Message.Contains("(package 'Buk.Std.Kernel')")
            )
        | result -> failwithf "canonical Result assigned to a shadowing type: %A" result

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``ordinary surface survives deleted producer sources``() =
        Helpers.withArtifactRoot "ordinary-surface" (fun root ->
            let library = Path.Combine(root, "surface")
            let app = Path.Combine(root, "app")

            for directory in [ library; app ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            let producer = Path.Combine(library, "src", "surface.buk")

            File.WriteAllText(
                producer,
                "module Surface; const Hidden: StringView = \"private\"; export const Public: StringView = \"public\"; export struct Labels[T] { export const Text: StringView = \"hello\"; } @must_drop struct Guard { Value: i32; @cleanup func Close(take self) { } } func Helper(): i32 { return 2; } export func Select[T](value: T, flag: bool): T requires T: Copy { return if flag { let text = Hidden; _ = text; use guard = Guard { Value: Helper() }; let extra = Helper(); _ = extra; value } else { match flag { false | true => { value }, } }; }"
            )

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"surface\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            let source =
                "module Main; import Surface.{Labels, Public, Select}; export func Main(): i32 { if Labels[i32].Text.ByteLength() != 5 or Public.ByteLength() != 6 { return 1; } if Select[i32](42, false) != 42 or Select[i32](42, true) != 42 { return 2; } return 42; }"

            let appSource = Path.Combine(app, "src", "main.buk")
            File.WriteAllText(appSource, source)
            let manifest = Path.Combine(app, "buk.toml")

            File.WriteAllText(
                manifest,
                "[package]\nname = \"surface-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nsurface = { path = \"../surface\" }\n"
            )

            let output = Path.Combine(root, "out")
            let artifact = Service.build manifest output |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

            for path in [ producer; appSource ] do
                Assert.StartsWith(Path.GetFullPath root + string Path.DirectorySeparatorChar, Path.GetFullPath path)
                File.Delete path
                Assert.False(File.Exists path)

            let consumer = source.Replace("Select[i32]", "Select[u8]")

            let compiled =
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create 920)
                    (Encoding.UTF8.GetBytes consumer)
                    [ StableKey.create "surface" |> Helpers.get, Path.Combine(output, "surface.bki"), true ]
                |> Helpers.get

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    []
                    (Path.Combine(root, "source-free"))

            Assert.Equal(42, Helpers.run executable))

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Inference")>]
    member _.``call anchors execute with producer sources unavailable``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-call-anchors-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for directory in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let producer = Path.Combine(library, "src", "model.buk")

        File.WriteAllText(
            producer,
            "module Anchors; export union Option[T] { None, Some(T) } export func Find(): Option[u64] { return .Some(42); } export func Wrap[T](value: Option[T], fallback: T): T requires T: Copy { return match value { .Some(item) => item, .None => fallback, }; } export func Fixed[T](values: [T; 3], seed: T): T requires T: Copy { return seed; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"anchors\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let source =
            "module Main; import Anchors.{Find,Wrap,Fixed}; export func Main(): i32 { let data: [i64; 3] = [1,2,3]; let value = Wrap(fallback: 0, value: Find()); let fixed = Fixed(data, 40); let listed = Fixed([data[0], 2, 3], 40); let repeated = Fixed(seed: 40, values: [data[0]; 3]); if value == 42 and fixed == 40 and listed == 40 and repeated == 40 { return 42; } return 1; }"

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"anchor-consumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ producer; appSource ] do
            Assert.StartsWith(Path.GetFullPath root + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        // Select a fresh array application after deleting both packages' source.
        let consumer = source.Replace("[i64; 3]", "[u8; 3]")

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 910)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "anchors" |> Helpers.get, Path.Combine(output, "anchors.bki"), true ]
            |> Helpers.get

        Assert.Equal(
            42,
            Helpers.run (
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    []
                    (Path.Combine(root, "source-free"))
            )
        )


    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``associated scalar expressions preserve source deleted metadata and dispatch``() =
        let source =
            "module Main; import Numbers.{Number,Flag,Valued,Policy,Keep}; export func Main(): i32 { if Number.Value != 42 { return 1; } if not Flag.Value { return 2; } if Number.Capacity != 41 { return 3; } if Flag.Capacity != 43 { return 4; } return Keep(Number { Payload: Number.Value }).Payload; }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; const Seed = 20; struct Self { const Seed = 99; } struct Settings { const Step = 1; } export interface Valued { type Item; const Value: Self.Item; } export interface Policy { const Capacity: i32 = Seed * 2 + Settings.Step; } export struct Number { Payload: i32; const Seed = 42; } export struct Flag { Payload: bool; } conform Number to Valued { type Item = i32; const Value: i32 = Self.Seed; } conform Flag to Valued { type Item = bool; const Value: bool = not false; } conform Number to Policy; conform Flag to Policy { const Capacity: i32 = Seed * 2 + 3; } export func Keep[T](value: T): T requires T: Valued + Copy { return value; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"associated-constant-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let consumer =
            "module Main; import Numbers.{Number,Flag,Valued,Policy,Keep}; export func Main(): i32 { if Number.Value != 42 { return 1; } if not Flag.Value { return 2; } if Number.Capacity != 41 { return 3; } if Flag.Capacity != 43 { return 4; } if Keep(Flag { Payload: Flag.Value }).Payload { return Number.Value; } return 5; }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "associated-constant-values" |> Helpers.get,
                  Path.Combine(output, "associated-constant-values.bki"),
                  true ]
            |> Helpers.get

        let builtins = Helpers.builtins compiled.Bound.Context

        for ownerName, interfaceName, slotName, expectedType, expectedValue in
            [ "Number", "Valued", "Value", builtins.I32, BoundInt32Constant 42
              "Flag", "Valued", "Value", builtins.Bool, BoundBooleanConstant true
              "Number", "Policy", "Capacity", builtins.I32, BoundInt32Constant 41
              "Flag", "Policy", "Capacity", builtins.I32, BoundInt32Constant 43 ] do
            let owner = compiled.Bound.Types |> List.find (fun value -> value.Name = ownerName)

            let interface' =
                compiled.Bound.Interfaces |> List.find (fun value -> value.Name = interfaceName)

            let conformance =
                compiled.Bound.Conformances
                |> List.filter (fun value ->
                    value.TargetTypeId = owner.TypeId && value.InterfaceId = interface'.InterfaceId)
                |> List.exactlyOne

            let slot, value = conformance.AssociatedConsts |> List.exactlyOne
            Assert.Equal(slotName, slot)
            Assert.Equal(expectedType, value.Type)
            Assert.Equal(expectedValue, value.Kind)

        let policy =
            compiled.Bound.Interfaces |> List.find (fun value -> value.Name = "Policy")

        let _, typeId, defaultValue = policy.AssociatedConsts |> List.exactlyOne
        Assert.Equal(builtins.I32, typeId)
        Assert.Equal(BoundInt32Constant 41, defaultValue.Value.Kind)

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``constant repeat counts survive a fresh generic source-deleted instantiation``() =
        let source =
            "module Main; import Counts.{Answer,Capacity}; export func Main(): i32 { let values: [u8; Capacity] = [42; Capacity]; if values.Count() != 3 { return 7; } if values[2] != 42 { return 8; } return Answer(true); }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "counts")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "counts.buk")

        File.WriteAllText(
            librarySource,
            "module Counts; const Extra: usize = 1; export const Capacity: usize = Extra + 2; func Next(change count: i32): i32 { count = count + 1; return count; } export func Answer[T](marker: T): i32 { marker; const Empty: usize = Capacity - Capacity; var count = 0; let empty: [i32; Empty] = [Next(change count); Empty]; if count != 1 { return 1; } let values: [i32; Capacity] = [Next(change count); Capacity]; if count != 2 { return 2; } if empty.Count() != 0 { return 3; } if values.Count() != 3 { return 4; } if values[0] != 2 { return 5; } let index: usize = 2; if values[index] != 2 { return 6; } return 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"constant-repeat-counts\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\ncounts = { path = \"counts\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(source.Replace("Answer(true)", "Answer(17)")))
                [ StableKey.create "constant-repeat-counts" |> Helpers.get,
                  Path.Combine(output, "constant-repeat-counts.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "Callable")>]
    member _.``local constants survive a fresh generic source-deleted instantiation``() =
        let source =
            "module Main; import Numbers.{Answer}; export func Main(): i32 { return Answer(true); }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        let producer =
            "module Numbers; export func Answer[T](marker: T): i32 { marker; const Seed: i32 = 21; const Result = Seed * 2; let work: scoped func(): i32 = [] || Result; return work(); }"

        File.WriteAllText(librarySource, producer)

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"local-constant-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let bound =
            Helpers.parse producer
            |> Binding.bindModule (Helpers.semanticContext ())
            |> Helpers.get

        Assert.DoesNotContain(bound.ClosureAuthorityFacts, fun value -> value.Role = ClosureCapture)

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let consumer = source.Replace("Answer(true)", "Answer(17)")

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "local-constant-values" |> Helpers.get,
                  Path.Combine(output, "local-constant-values.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generic inherent constants preserve template owners after source deletion``() =
        let source =
            "module Main; import Numbers.{Owner,Other,Read}; type Alias[T] = Owner[T]; export func Main(): i32 { if Alias[i32].Value != 42 { return 1; } if Other[i32].Value != 17 { return 2; } return Read(17); }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; export struct Owner[T] { export const Value = Owner[T].Half * 2; const Half = 21; } export struct Other[T] { export const Value = 17; } export func Read[T](marker: T): i32 { marker; return Owner[T].Value; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"generic-inherent-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let compile consumer =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer: string))
                [ StableKey.create "generic-inherent-values" |> Helpers.get,
                  Path.Combine(output, "generic-inherent-values.bki"),
                  true ]

        let consumer = source.Replace("[i32]", "[bool]").Replace("Read(17)", "Read(true)")
        let compiled = compile consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match compile (consumer.Replace("Alias[bool].Value", "Alias[bool].Half")) with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Stage = "binding")
        | other -> failwithf "private generic inherent constant crossed its declaration owner: %A" other

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``inherent constants preserve exported owners after source deletion``() =
        let source =
            "module Main; import Numbers.{Answer,Other}; type Alias = Answer; export func Main(): i32 { if Other.Value != 17 { return 1; } return Alias.Value; }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; export struct Answer { const Half = 21; export const Value = Answer.Half * 2; } export struct Other { export const Value = 17; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"inherent-constant-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let compile (consumer: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "inherent-constant-values" |> Helpers.get,
                  Path.Combine(output, "inherent-constant-values.bki"),
                  true ]

        let compiled = compile source |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match compile (source.Replace("Alias.Value", "Alias.Half")) with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Stage = "binding")
        | result -> failwithf "private inherent constant crossed its owner: %A" result

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``module constants survive source deletion without runtime wrappers``() =
        let source =
            "module Main; import Numbers.{Answer,Floor,Limit,Enabled}; export func Main(): i32 { if Floor != -9223372036854775808 { return 1; } if Limit != 4294967295 { return 2; } if not Enabled { return 3; } return Answer; }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; const Half = 21; export const Answer = Half * 2; export const Floor: i64 = -9223372036854775808; export const Limit: u32 = 4294967295; export const Enabled = true and (Answer == 42);"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"constant-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "constant-values" |> Helpers.get, Path.Combine(output, "constant-values.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        for declaration in
            [ "func Answer(): i32 { return 1; }"
              "struct Answer { Value: i32; }"
              "type Answer = i32;"
              "interface Answer {}" ] do
            let conflicting =
                $"module Main; import Numbers.{{Answer}}; {declaration} export func Main(): i32 {{ return 42; }}"

            match
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes conflicting)
                    [ StableKey.create "constant-values" |> Helpers.get,
                      Path.Combine(output, "constant-values.bki"),
                      true ]
            with
            // A declaration and an import of one name bind it twice in one module (SEM370, MN2).
            | Error(ConsumerDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM370")
            | result -> failwithf "imported constant collision was not rejected by binding: %A" result

        match
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes "module Main; import Numbers.{Half}; export func Main(): i32 { return Half; }")
                [ StableKey.create "constant-values" |> Helpers.get, Path.Combine(output, "constant-values.bki"), true ]
        with
        // The published host resolves the import exactly as a build does (MD6): the private constant
        // is not exported, so the import itself is rejected.
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM212" && diagnostic.Stage = "import")
        | result -> failwithf "private constant crossed the published contract: %A" result

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``associated reader errors execute through source free generic capsules``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-reader-errors-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for path in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(path, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "reader.buk")

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"readermodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            librarySource,
            "module Reader.Model; export interface Reader { type Error; func Read(change self): i32 fails Self.Error; } export func ReadOne[R](change input: R): i32 fails R.Error requires R: Reader { return try input.Read(); }"
        )

        let source =
            "module Main; import Reader.Model.{Reader,ReadOne}; union LeftError { Left(i32) } union RightError { Right(i32) } struct LeftInput { Code: i32; func Read(change self): i32 fails LeftError { fail LeftError.Left(self.Code); } } struct RightInput { Code: i32; func Read(change self): i32 fails RightError { fail RightError.Right(self.Code); } } conform LeftInput to Reader { type Error = LeftError; } conform RightInput to Reader { type Error = RightError; } export func Main(): i32 { var left = LeftInput { Code: 20 }; var right = RightInput { Code: 22 }; let a = ReadOne(change left) catch { .Left(value) => value, }; let b = ReadOne(change right) catch { .Right(value) => value, }; if a != 20 { return 0; } if b != 22 { return 0; } return a + b; }"

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"readerconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; appSource ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let host = Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "readermodel" |> Helpers.get, Path.Combine(output, "readermodel.bki"), true ]
            |> Helpers.get

        let extension = if OperatingSystem.IsWindows() then ".obj" else ".o"
        let objectPath = Path.Combine(output, "reader-free" + extension)
        File.WriteAllBytes(objectPath, compiled.Artifact.ObjectBytes)
        let executable = Path.Combine(output, "reader-free.exe")

        let plan =
            Buk.Compiler.Service.createLinkPlanMany
                host
                (Helpers.nativeLinker ())
                [ objectPath; Path.Combine(output, "readermodel" + extension) ]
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
        link.WaitForExit()
        Assert.True(link.ExitCode = 0, link.StandardOutput.ReadToEnd() + link.StandardError.ReadToEnd())
        Assert.Equal(42, Helpers.run executable)

    [<Theory; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    [<InlineData("func Answer[const N: usize](): usize { return N + 1; }",
                 "if Answer[40 + 1]() == 42 { return 42; } return 0;")>]
    [<InlineData("func Make[const N: usize](): [i32; N + 1] { return [42; N + 1]; }",
                 "let values = Make[1](); return values[1];")>]
    [<InlineData("func Answer[const N: usize](): i32 { let values: [i32; N + 1] = [42; N + 1]; return values[N]; }",
                 "return Answer[1]();")>]
    member _.``const generic native values and dependent extents specialize``(declaration: string, body: string) =
        let root =
            Helpers.tempSourcePackage $"module Main; {declaration} export func Main(): i32 {{ {body} }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData(false);
      InlineData(true);
      Trait("Category", "Native");
      Trait("Category", "Projection");
      Trait("Category", "SemanticCore")>]
    member _.``associated const recipes select fresh source-deleted subjects in the same process``(defaulted: bool) =
        let declaration =
            if defaulted then
                "export interface Policy[const N: usize] { const Value: usize = N + 1; } export struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy[N];"
            else
                "export interface Policy { const Value: usize; } export struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy { const Value: usize = N + 1; }"

        let consumer argument expected =
            $"module Main; import Numbers.{{Owner,Policy}}; export func Main(): i32 {{ if Owner[{argument}].Value == {expected} {{ return 42; }} return 0; }}"

        let root = Helpers.tempSourcePackage (consumer 41 42)
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")
        File.WriteAllText(librarySource, $"module Numbers; {declaration}")

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"const-associated-recipes\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        // Same-process source-deleted evidence: Owner[42] was not selected by
        // the producer build. Its supplied/default recipe must yield 43 rather
        // than reusing the previously selected Owner[41] value of 42.
        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer 42 43))
                [ StableKey.create "const-associated-recipes" |> Helpers.get,
                  Path.Combine(output, "const-associated-recipes.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``constrained generic associated constants select distinct concrete subjects``() =
        let source =
            "module Main; interface Valued { const Value: i32; } struct First {} struct Second {} conform First to Valued { const Value: i32 = 41; } conform Second to Valued { const Value: i32 = 43; } func Read[T](): i32 requires T: Valued { return T.Value; } export func Main(): i32 { if Read[First]() != 41 { return 1; } if Read[Second]() != 43 { return 2; } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native"); Trait("Category", "SemanticCore"); Trait("Category", "PanicCore")>]
    [<InlineData("true", 42); InlineData("false", 101)>]
    member _.``constrained Boolean associated constants preserve lazy right operand execution``
        (enabled: string, expected: int)
        =
        let source =
            $"module Main; interface Switch {{ const Enabled: bool; }} struct Choice {{}} conform Choice to Switch {{ const Enabled: bool = {enabled}; }} func Check[T](): bool requires T: Switch {{ return T.Enabled or (1 / 0 == 0); }} export func Main(): i32 {{ if Check[Choice]() {{ return 42; }} return 0; }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``constrained associated reads instantiate unseen source-deleted subjects in the same process``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; import Values.{First,Second,Valued,Read}; export func Main(): i32 { if Read[First]() == 41 { return 42; } return 1; }"

        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Values; export interface Valued { const Value: i32; } export struct First {} export struct Second {} conform First to Valued { const Value: i32 = 41; } conform Second to Valued { const Value: i32 = 43; } export func Read[T](): i32 requires T: Valued { return T.Value; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"constrained-associated-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)
        // Same-process evidence: the producer only instantiated Read[First].
        // With both sources deleted, Read[Second] must specialize from its capsule.
        let consumer =
            "module Main; import Values.{First,Second,Valued,Read}; export func Main(): i32 { if Read[Second]() != 43 { return 1; } if Read[First]() != 41 { return 2; } return 42; }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "constrained-associated-values" |> Helpers.get,
                  Path.Combine(output, "constrained-associated-values.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Theory; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    [<InlineData("func Read[T](): i32 requires T: Sized { let values: [i32; T.Capacity] = [42; T.Capacity]; return values[T.Capacity - 1]; }",
                 "return Read[Choice]();")>]
    [<InlineData("func Make[T](): [i32; T.Capacity] requires T: Sized { return [42; T.Capacity]; }",
                 "let values = Make[Choice](); return values[1];")>]
    [<InlineData("func Count[const N: usize](): usize { return N; } func Read[T](): usize requires T: Sized { return Count[T.Capacity](); }",
                 "if Read[Choice]() == 2 { return 42; } return 0;")>]
    member _.``constrained associated constants normalize in required positions``(declaration: string, body: string) =
        let source =
            $"module Main; interface Sized {{ const Capacity: usize; }} struct Choice {{}} conform Choice to Sized {{ const Capacity: usize = 2; }} {declaration} export func Main(): i32 {{ {body} }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``dependent inherent constants select distinct concrete arguments and forward generically``() =
        let source =
            "module Main; struct Owner[const N: usize] { const Value: usize = N + 1; } func Read[const N: usize](): usize { return Owner[N].Value; } func Forward[const N: usize](): usize { return Read[N](); } export func Main(): i32 { if Owner[40].Value != 41 { return 1; } if Owner[41].Value != 42 { return 2; } if Forward[40]() != 41 { return 3; } if Forward[41]() != 42 { return 4; } return 42; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``dependent inherent constants instantiate unseen source-deleted arguments in the same process``() =
        let consumer argument expected =
            $"module Main; import Numbers.{{Owner,Forward}}; export func Main(): i32 {{ if Owner[{argument}].Value != {expected} {{ return 1; }} if Forward[{argument}]() != {expected} {{ return 2; }} return 42; }}"

        let root = Helpers.tempSourcePackage (consumer 40 41)
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; export struct Owner[const N: usize] { export const Value: usize = N + 1; } func Read[const N: usize](): usize { return Owner[N].Value; } export func Forward[const N: usize](): usize { return Read[N](); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"dependent-inherent-values\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)
        // Same-process evidence: the producer selected only N = 40. The capsule
        // must instantiate N = 41 and retain the private Read dependency.
        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer 41 42))
                [ StableKey.create "dependent-inherent-values" |> Helpers.get,
                  Path.Combine(output, "dependent-inherent-values.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "SemanticCore")>]
    member _.``source-deleted associated override cannot hide overflowing generic default``() =
        let consumer argument =
            $"module Main; import Numbers.{{Owner,Policy}}; export func Main(): i32 {{ if Owner[{argument}].Value == 42 {{ return 42; }} return 0; }}"

        let root = Helpers.tempSourcePackage (consumer "1")
        let library = Path.Combine(root, "values")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "values.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers; export interface Policy[const N: usize] { const Value: usize = N + 1; } export struct Owner[const N: usize] {} conform[const N: usize] Owner[N] to Policy[N] { const Value: usize = 42; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"const-default-overflow\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nvalues = { path = \"values\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)
        // Same-process evidence: the valid producer selected only N = 1. The
        // unseen maximum argument must check the transported default before
        // accepting its otherwise valid override; no consumer artifact is legal.
        match
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes(consumer "18446744073709551615"))
                [ StableKey.create "const-default-overflow" |> Helpers.get,
                  Path.Combine(output, "const-default-overflow.bki"),
                  true ]
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Id = "SEM323"
                    && diagnostic.Message = "constant arithmetic overflows its declared integer width"
            )
        | result -> failwithf "expected source-deleted declared-default overflow, got %A" result

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``consuming From preserves allocated diagnostic backing``(reuseSource: bool) =
        let source =
            """module Main;
import Std.Kernel.{From};
import Std.Kernel.Text.{TextEquals};
import Std.Memory.Text.{String};
struct AppError { Message: String; }
conform AppError to From[String] {
    func From(take value: String): AppError { return AppError { Message: take value }; }
}
func Reject(take value: String): i32 fails String { fail value; }
func Forward(take value: String): i32 fails AppError { return try Reject(take value); }
func Recover(take error: AppError): i32 {
    if TextEquals(error.Message.AsView(), "owned diagnostic") { return 42; }
    return 1;
}
func Run(in storage: Allocator): i32 fails AllocError {
    let message = try String.ToOwned("owned diagnostic");
    let answer = Forward(take message) catch { error => Recover(take error), };
    REUSE
    return answer;
}
export func Main(in storage: Allocator): i32 { return Run() catch { _ => 2, }; }
"""
            |> fun text ->
                text.Replace(
                    "REUSE",
                    if reuseSource then
                        "let invalid = message.ByteLength();"
                    else
                        ""
                )

        let root = Helpers.tempKernelSourcePackage source
        let memory = Path.Combine(Path.GetDirectoryName root, "Std.Memory")
        Helpers.copyStdPackage "Std.Memory" memory

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "memory = { path = \"../Std.Memory\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel"; "Buk.Std.Memory" ]
        |> Helpers.get
        |> ignore

        let result = Service.build manifest (Path.Combine(root, "out"))

        if reuseSource then
            match result with
            | Error(UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
            | value -> failwithf "expected retired String diagnostic, got %A" value
        else
            let artifact = result |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData("panic"); InlineData("trap"); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``implicit From excludes abnormal exits while explicit calls retain them``(exitKind: string) =
        let prefix =
            $"module Main; import Std.Kernel.{{From}}; enum Low {{ Bad }} struct High {{ Value: Low; }} conform High to From[Low] {{ func From(take value: Low): High {{ {exitKind}; }} }} "

        let implicitRoot =
            Helpers.tempKernelSourcePackage (
                prefix
                + "func Reject(): i32 fails Low { fail Low.Bad; } func Forward(): i32 fails High { return try Reject(); } export func Main(): i32 { return Forward() catch { _ => 42, }; }"
            )

        match Service.build (Path.Combine(implicitRoot, "buk.toml")) (Path.Combine(implicitRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM137")
        | value -> failwithf "expected ineligible implicit conversion, got %A" value

        let explicitRoot =
            Helpers.tempKernelSourcePackage (
                prefix
                + "export func Main(): i32 { let value = High.From(Low.Bad); return 42; }"
            )

        let artifact =
            Service.build (Path.Combine(explicitRoot, "buk.toml")) (Path.Combine(explicitRoot, "out"))
            |> Helpers.get

        let exitCode = Helpers.run artifact.ExecutablePath

        if exitKind = "panic" then
            Assert.Equal(101, exitCode)
        else
            Assert.NotEqual(42, exitCode)
            Assert.NotEqual(101, exitCode)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("default", "direct", 11); InlineData("inherent", "direct", 22); InlineData("explicit", "direct", 33)>]
    [<InlineData("default", "generic", 11); InlineData("inherent", "generic", 22); InlineData("explicit", "generic", 33)>]
    [<InlineData("default", "erased", 11); InlineData("inherent", "erased", 22); InlineData("explicit", "erased", 33)>]
    member _.``S04 nominal selection preserves distinct default inherent and explicit results``
        (kind: string, route: string, expected: int)
        =
        let inherent =
            if kind = "default" then
                ""
            else
                "func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 22; }"

        let witness =
            if kind = "explicit" then
                "{ func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 33; } }"
            else
                ";"
        // Opaque return is the existing static nominal interface boundary; a
        // concrete Owner.Read call would intentionally name its inherent member.
        let call =
            match route with
            | "direct" -> "let value = Open(); return value.Read();"
            | "generic" -> "return Through(Owner { Value: 0 });"
            | _ -> "let value = Owner { Value: 0 }; return Dynamic(value);"

        let source =
            $"module Main; interface Reader {{ func Read(self): i32 [pure, noalloc, no_panic, no_trap] {{ return 11; }} }} struct Owner {{ Value: i32; {inherent} }} conform Owner to Reader {witness} func Open(): opaque Reader {{ return Owner {{ Value: 0 }}; }} func Through[T](value: T): i32 requires T: Reader {{ return value.Read(); }} func Dynamic(value: erased Reader): i32 {{ return value.Read(); }} export func Main(): i32 {{ {call} }}"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(expected, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 defaults substitute associated slots and method parameters``() =
        let source =
            "module Main; interface Echo { type Item; func ItemValue(take value: Self.Item): Self.Item [pure, noalloc] { return take value; } func Generic[T](take value: T): T [pure, noalloc] { return value; } } struct Owner { Value: i32; } conform Owner to Echo { type Item = i32; } func Through[T](take value: T.Item): T.Item requires T: Echo { return T.ItemValue(take value); } func GenericOwner[O,T](take value: T): T requires O: Echo { return O.Generic[T](take value); } export func Main(): i32 { let number = GenericOwner[Owner,i32](20); let flag = GenericOwner[Owner,bool](true); if flag { return Through[Owner](22) + number; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)


    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 generic default associated prefix substitutes i32``() =
        let source =
            "module Main; interface Echo { type Item; func Generic[T](take value: T): T [pure, noalloc] { return value; } } struct Owner { Value: i32; } conform Owner to Echo { type Item = i32; } func GenericOwner[O,T](take value: T): T requires O: Echo { return O.Generic[T](take value); } export func Main(): i32 { return GenericOwner[Owner,i32](42); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 generic default associated prefix substitutes bool``() =
        let source =
            "module Main; interface Echo { type Item; func Generic[T](take value: T): T [pure, noalloc] { return value; } } struct Owner { Value: i32; } conform Owner to Echo { type Item = i32; } func GenericOwner[O,T](take value: T): T requires O: Echo { return O.Generic[T](take value); } export func Main(): i32 { if GenericOwner[Owner,bool](true) { return 42; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 associated slot default ItemValue through owner``() =
        let source =
            "module Main; interface Echo { type Item; func ItemValue(take value: Self.Item): Self.Item [pure, noalloc] { return take value; } } struct Owner { Value: i32; } conform Owner to Echo { type Item = i32; } func Through[T](take value: T.Item): T.Item requires T: Echo { return T.ItemValue(take value); } export func Main(): i32 { return Through[Owner](42); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``S04 generic default associated prefix survives source deletion``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-s04-echo-default-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for directory in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "model.buk")

        let source =
            "module Main; import Selection.Model.{Echo,Owner,GenericOwner,Through}; export func Main(): i32 { let number = GenericOwner[Owner,i32](20); let flag = GenericOwner[Owner,bool](true); if flag { return Through[Owner](22) + number; } return 0; }"

        File.WriteAllText(
            librarySource,
            "module Selection.Model; export interface Echo { type Item; func ItemValue(take value: Self.Item): Self.Item [pure, noalloc] { return take value; } func Generic[T](take value: T): T [pure, noalloc] { return value; } } export struct Owner { Value: i32; } conform Owner to Echo { type Item = i32; } export func Through[T](take value: T.Item): T.Item requires T: Echo { return T.ItemValue(take value); } export func GenericOwner[O,T](take value: T): T requires O: Echo { return O.Generic[T](take value); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"echomodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"echoconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; appSource ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "echomodel" |> Helpers.get, Path.Combine(output, "echomodel.bki"), true ]
            |> Helpers.get

        Assert.Equal(
            42,
            Helpers.run (
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    []
                    (Path.Combine(output, "source-free"))
            )
        )


    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``S04 exported unused defaults and producer mapping execute after source deletion``() =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-s04-defaults-" + Guid.NewGuid().ToString("N"))

        let library = Path.Combine(root, "library")
        let app = Path.Combine(root, "app")

        for directory in [ library; app ] do
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        let librarySource = Path.Combine(library, "src", "model.buk")

        let source =
            "module Main; import Selection.Model.{Reader,Unused,Owner,ReadOne}; struct Local { Value: i32; } conform Local to Unused; func AnswerFrom[T](): i32 requires T: Unused { return T.Answer(); } export func Main(): i32 { let native = ReadOne(Owner { Value: 0 }); let fresh = AnswerFrom[Local](); if native == 22 { return fresh; } return 0; }"

        File.WriteAllText(
            librarySource,
            "module Selection.Model; export interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 11; } } export interface Unused { func Answer(): i32 [pure, noalloc, no_panic, no_trap] { return 42; } } export struct Owner { Value: i32; export func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return 22; } } conform Owner to Reader; export func ReadOne[T](value: T): i32 requires T: Reader { return value.Read(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"selectionmodel\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let appSource = Path.Combine(app, "src", "main.buk")
        File.WriteAllText(appSource, source)
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"selectionconsumer\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmodel = { path = \"../library\" }\n"
        )

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for path in [ librarySource; appSource ] do
            Assert.StartsWith(Path.GetFullPath(root) + string Path.DirectorySeparatorChar, Path.GetFullPath path)
            File.Delete path
            Assert.False(File.Exists path)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "selectionmodel" |> Helpers.get, Path.Combine(output, "selectionmodel.bki"), true ]
            |> Helpers.get

        Assert.Equal(
            42,
            Helpers.run (
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.ObjectBytes
                    []
                    (Path.Combine(output, "source-free"))
            )
        )

        let hiddenDefault =
            "module Main; import Selection.Model.{Reader,Unused,Owner,ReadOne}; export func Main(): i32 { return Unused_Answer_default(); }"

        let hiddenResult =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 2)
                (Encoding.UTF8.GetBytes hiddenDefault)
                [ StableKey.create "selectionmodel" |> Helpers.get, Path.Combine(output, "selectionmodel.bki"), true ]

        Assert.Contains("SEM017", sprintf "%A" hiddenResult)
    // Same-process source deletion and host-native execution only; this does
    // not assert a fresh compiler process or Linux execution on Windows.


    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``private selected From survives fresh source deleted generic instantiation``() =
        let source =
            "module Main; import Conversion.{Probe}; export func Main(): i32 { return Probe(7); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "conversion")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "conversion.buk")

        File.WriteAllText(
            librarySource,
            "module Conversion; import Std.Kernel.{From}; struct Low { Code: i32; } struct High { Error: Low; } conform High to From[Low] { func From(take value: Low): High { return High { Error: value }; } } func Reject(): i32 fails Low { fail Low { Code: 42 }; } func Translate[T](marker: T): i32 fails High { return try Reject(); } export func Probe[T](marker: T): i32 { return Translate(marker) catch { error => error.Error.Code, }; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"s04-conversion\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "conversion = { path = \"conversion\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let kernelSources =
            Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel"))

        for path in [ librarySource; Path.Combine(root, "src", "main.buk") ] @ kernelSources do
            Assert.StartsWith(
                Path.GetFullPath(Path.GetDirectoryName root)
                + string Path.DirectorySeparatorChar,
                Path.GetFullPath path
            )

            File.Delete path
            Assert.False(File.Exists path)
        // The producer built i32. A bool instantiation forces capsule substitution
        // after all participating sources are absent, including private error types.
        let consumer = source.Replace("Probe(7)", "Probe(false)")

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 904)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "s04-conversion" |> Helpers.get, Path.Combine(output, "s04-conversion.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let privateConsumer =
            "module Main; import Conversion.{Low}; export func Main(): i32 { let hidden = Low { Code: 42 }; return hidden.Code; }"

        Assert.True(
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 905)
                (Encoding.UTF8.GetBytes privateConsumer)
                [ StableKey.create "s04-conversion" |> Helpers.get, Path.Combine(output, "s04-conversion.bki"), true ]
            |> Result.isError
        )

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection"); Trait("Category", "NumericConversion")>]
    member _.``checked numeric conformance survives source deleted generic instantiation``() =
        let source =
            "module Main; import Numeric.{Pair,Probe}; import Std.Kernel.{From}; export func Main(): i32 { let seed = Pair(0, 42); seed; let checked: u8 = Probe(false, 42) catch { .OutOfRange => 0, _ => 0, }; return i32.From(checked); }"

        let root = Helpers.tempKernelSourcePackage source
        let library = Path.Combine(root, "numeric")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "numeric.buk")

        File.WriteAllText(
            librarySource,
            "module Numeric; import Std.Kernel.{NumericConversionError,TryFrom}; export func Pair[T](first: T, second: T): T requires T: Copy { first; return second; } export func Probe[T,S,D](marker: T, value: S): D fails NumericConversionError requires D: TryFrom[S] { marker; return try D.TryFrom(value); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"s05-numeric\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "numeric = { path = \"numeric\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let kernelSources =
            Helpers.packageSourceFiles (Path.Combine(Path.GetDirectoryName root, "Std.Kernel"))

        for path in [ librarySource; Path.Combine(root, "src", "main.buk") ] @ kernelSources do
            File.Delete path
            Assert.False(File.Exists path)

        let consumer =
            "module Main; import Numeric.{Pair,Probe}; import Std.Kernel.{From}; export func Main(): i32 { let byte: u8 = 42; let delayed = Pair(0, byte); let wide: u32 = 42; let checked: u8 = Probe(7, wide) catch { .OutOfRange => 0, _ => 0, }; checked; return i32.From(delayed); }"

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 906)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "s05-numeric" |> Helpers.get, Path.Combine(output, "s05-numeric.bki"), true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Ffi"); Trait("Category", "NumericConversion")>]
    member _.``native integer bridges execute in both directions``() =
        let source =
            "module Main; import Std.Kernel.{From}; func Exact[T,S](take value: S): T requires T: From[S] { return T.From(take value); } export func Main(): i32 { let count: usize = 42; let size: C.Size = Exact(count); let round: usize = Exact(size); let signed: isize = -1; let nativeSigned: C.SSize = Exact(signed); let roundSigned: isize = Exact(nativeSigned); if round == 42 { if roundSigned == -1 { return 42; } } return 0; }"

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``S04 default template identities do not reserve source function names``() =
        let source =
            "module Main; interface Reader { func Read(): i32 [pure, noalloc] { return 11; } } interface A_B { func C(): i32 [pure, noalloc] { return 1; } } interface A { func B_C(): i32 [pure, noalloc] { return 2; } } func default_Reader_Read(): i32 { return 20; } func Reader_Read_default(): i32 { return 22; } export func Main(): i32 { return default_Reader_Read() + Reader_Read_default(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generic interface methods and default sibling failures survive source deletion``() =
        let producer =
            "module Shapes; export enum Full { Overflow } export interface Sink { type Error; func Put(change self, value: i32) fails Self.Error; func PutTwice(change self, value: i32) fails Self.Error { try self.Put(value); try self.Put(value); } } export interface Render { func Render[W](self, change writer: W) fails W.Error requires W: Sink; } export struct Counter { Total: i32; Limit: i32; } conform Counter to Sink { type Error = Full; func Put(change self, value: i32) fails Full { if self.Total + value > self.Limit { fail Full.Overflow; } self.Total = self.Total + value; } } export struct Point { X: i32; Y: i32; } conform Point to Render { func Render[W](self, change writer: W) fails W.Error requires W: Sink { try writer.PutTwice(self.X); try writer.Put(self.Y); } } export func RenderAll[T, W](value: T, change writer: W): i32 fails W.Error requires T: Render, W: Sink { try value.Render(change writer); return 0; }"

        // The consumer adds its own Render conformance, calls the method
        // through its own bound with inferred and written method arguments,
        // and instantiates the published generic caller with a fresh type.
        let consumer =
            "module Main; import Shapes.{Full, Sink, Render, Counter, Point, RenderAll}; struct Pair { Left: i32; } conform Pair to Render { func Render[W](self, change writer: W) fails W.Error requires W: Sink { try writer.PutTwice(self.Left); } } func Local[T, W](value: T, change writer: W): i32 fails W.Error requires T: Render, W: Sink { try value.Render(change writer); try value.Render[W](change writer); return 0; } export func Main(): i32 { var counter = Counter { Total: 0, Limit: 100 }; let first = RenderAll(Point { X: 5, Y: 2 }, change counter) catch { _ => 100, }; let second = RenderAll(Pair { Left: 5 }, change counter) catch { _ => 100, }; let third = Local(Pair { Left: 5 }, change counter) catch { _ => 100, }; var small = Counter { Total: 0, Limit: 7 }; let failed = RenderAll(Pair { Left: 5 }, change small) catch { .Overflow => 0, }; if small.Total != 5 { return 1; } return counter.Total + first + second + third + failed; }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "shapes")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "shapes.buk")
        File.WriteAllText(librarySource, producer)

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"interface-generic-shapes\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nshapes = { path = \"shapes\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath
        Assert.False(File.Exists librarySource)
        Assert.False(File.Exists sourcePath)

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "interface-generic-shapes" |> Helpers.get,
                  Path.Combine(output, "interface-generic-shapes.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``built in owners and generic defaults of generic interface methods survive source deletion``() =
        // Built-in receivers own member templates across the package boundary;
        // a producer default calls its generic sibling with inferred and
        // written arguments; the consumer calls producer members directly
        // with inferred and written arguments and through the published caller.
        let producer =
            "module Shapes; export interface Sink { type Error; func Put(change self, value: i32) fails Self.Error; } export interface Render { func Render[W](self, change writer: W) fails W.Error requires W: Sink; func RenderTwice[W](self, change writer: W) fails W.Error requires W: Sink { try self.Render(change writer); try self.Render[W](change writer); } } conform i32 to Render { func Render[W](self, change writer: W) fails W.Error requires W: Sink { try writer.Put(self); } } conform bool to Render { func Render[W](self, change writer: W) fails W.Error requires W: Sink { if self { try writer.Put(1); } } } export struct Point { X: i32; } conform Point to Render { func Render[W](self, change writer: W) fails W.Error requires W: Sink { try writer.Put(self.X); } } export func RenderAll[T, W](value: T, change writer: W): i32 fails W.Error requires T: Render, W: Sink { try value.Render(change writer); return 0; }"

        let consumer =
            "module Main; import Shapes.{Sink, Render, Point, RenderAll}; enum Full { Overflow } struct Tally { Total: i32; Limit: i32; } conform Tally to Sink { type Error = Full; func Put(change self, value: i32) fails Full { if self.Total + value > self.Limit { fail Full.Overflow; } self.Total = self.Total + value; } } func Direct(value: i32, flag: bool, point: Point, change tally: Tally): i32 fails Full { try value.Render(change tally); try flag.Render[Tally](change tally); try point.Render[Tally](change tally); try point.RenderTwice(change tally); return 0; } export func Main(): i32 { var tally = Tally { Total: 0, Limit: 100 }; let a = RenderAll(20, change tally) catch { _ => 100, }; let b = RenderAll(true, change tally) catch { _ => 100, }; let c = Direct(5, true, Point { X: 4 }, change tally) catch { _ => 100, }; var small = Tally { Total: 0, Limit: 3 }; let failed = RenderAll(Point { X: 4 }, change small) catch { .Overflow => 3, }; return tally.Total + a + b + c + failed; }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "shapes")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "shapes.buk")
        File.WriteAllText(librarySource, producer)

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"interface-generic-builtins\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nshapes = { path = \"shapes\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.Delete librarySource
        File.Delete sourcePath

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "interface-generic-builtins" |> Helpers.get,
                  Path.Combine(output, "interface-generic-builtins.bki"),
                  true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    // A package publishes only the conformances it declares. An intermediate
    // library that imports an interface with a generic method (and therefore
    // sees the producer's `conform i32 to Show`) must not republish the
    // producer's conformance or its member capsules as its own.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``intermediate libraries do not republish imported generic method conformances``() =
        let producer =
            "module Kern; export interface Sink { func Put(change self, value: i32); } export interface Show { func Show[W](self, change sink: W) requires W: Sink; } export struct One { V: i32; } export struct Two { V: i32; } export struct Three { V: i32; } conform One to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self.V); } } conform Two to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self.V * 2); } } conform Three to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self.V * 3); } } conform i32 to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self); } } conform bool to Show { func Show[W](self, change sink: W) requires W: Sink { if self { W.Put(change sink, 1); } } } export func Format[T, W](value: T, change sink: W) requires T: Show, W: Sink { value.Show(change sink); }"

        let intermediate =
            "module Mem; import Kern.{Show, Sink, Format, One}; export struct Builder { Total: i32; } conform Builder to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export struct Text { V: i32; } conform Text to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self.V); 7.Show(change sink); } } export func Render[T](value: T): i32 requires T: Show { var b = Builder { Total: 0 }; value.Show(change b); return b.Total; } export func Sum(): i32 { var b = Builder { Total: 0 }; 3.Show(change b); true.Show(change b); Format(One { V: 1 }, change b); return b.Total; }"

        // Sum = 3 + 1 + 1; Two = 8; Three = 3; 10; Text = 2 + 7; total 35.
        let consumer =
            "module Main; import Kern.{Two, Three}; import Mem.{Render, Sum, Text}; export func Main(): i32 { return Sum() + Render(Two { V: 4 }) + Render(Three { V: 1 }) + Render(10) + Render(Text { V: 2 }) + 7; }"

        let root = Helpers.tempSourcePackage consumer
        let producerRoot = Path.Combine(root, "kern")
        let intermediateRoot = Path.Combine(root, "mem")
        Directory.CreateDirectory(Path.Combine(producerRoot, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(intermediateRoot, "src")) |> ignore
        let producerSource = Path.Combine(producerRoot, "src", "kern.buk")
        let intermediateSource = Path.Combine(intermediateRoot, "src", "mem.buk")
        File.WriteAllText(producerSource, producer)
        File.WriteAllText(intermediateSource, intermediate)

        File.WriteAllText(
            Path.Combine(producerRoot, "buk.toml"),
            "[package]\nname = \"iface-kern\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        File.WriteAllText(
            Path.Combine(intermediateRoot, "buk.toml"),
            "[package]\nname = \"iface-mem\"\nkind = \"library\"\nroot = \"src\"\n\n[dependencies]\nkern = { path = \"../kern\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")

        File.AppendAllText(manifest, "\n[dependencies]\nkern = { path = \"kern\" }\nmem = { path = \"mem\" }\n")

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let load name =
            let package = StableKey.create name |> Helpers.get

            Projection.openBundle (Path.Combine(output, name + ".bki"))
            |> Result.bind (
                Projection.authenticate (CompilationHost.projectionTrust ()) package CompilationHost.projectionCohort
            )
            |> Result.bind Projection.verify
            |> Helpers.get

        let kern = load "iface-kern"
        let mem = load "iface-mem"

        // Ownership: the intermediate bundle carries no producer conformance
        // and no capsule defined by the producer.
        Assert.DoesNotContain(
            Projection.conformances mem,
            fun conformance -> (StableKey.value conformance.ConformanceKey).StartsWith("iface-kern/")
        )

        let capsules bundle =
            Projection.declarations bundle
            |> List.choose _.GenericCapsule
            |> List.distinct
            |> List.map (fun hash ->
                Projection.loadGeneric hash CompilationHost.projectionCohort bundle
                |> Helpers.get
                |> Projection.capsuleFacts)

        Assert.DoesNotContain(
            capsules mem,
            fun capsule -> (StableKey.value capsule.DefinitionKey).StartsWith("iface-kern/")
        )

        // Closure: each producer conformance member capsule holds exactly its
        // own definition; members of the same slot never enter each other.
        let memberCapsules =
            capsules kern
            |> List.filter (fun capsule -> (StableKey.value capsule.DefinitionKey).Contains("/conformance/"))

        Assert.Equal(5, memberCapsules.Length)

        for capsule in memberCapsules do
            Assert.Equal<StableKey list>([ capsule.DefinitionKey ], capsule.Definitions |> List.map _.DefinitionKey)

        // Hostile: a bundle that republishes the producer's builtin-target
        // conformance and member capsule as its own is still rejected.
        let producerMember =
            Projection.declarations kern
            |> List.find (fun declaration ->
                declaration.GenericCapsule.IsSome
                && (StableKey.value declaration.DeclarationKey).Contains("/conformance/")
                && Projection.conformances kern
                   |> List.exists (fun conformance ->
                       (StableKey.value conformance.TargetTypeKey).StartsWith("buk.builtin")
                       && conformance.MemberBindings
                          |> List.exists (_.Target >> (=) declaration.DeclarationKey)))

        let producerConformance =
            Projection.conformances kern
            |> List.find (fun conformance ->
                conformance.MemberBindings
                |> List.exists (_.Target >> (=) producerMember.DeclarationKey))

        let producerCapsule =
            Projection.loadGeneric producerMember.GenericCapsule.Value CompilationHost.projectionCohort kern
            |> Helpers.get
            |> Projection.capsuleFacts

        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "module Mem; export func Forty(): i32 { return 40; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let forgedPackage = StableKey.create "iface-mem" |> Helpers.get

        let baseline =
            Projection.projectModule
                forgedPackage
                CompilationHost.projectionCohort
                builtins
                bound
                hir
                (Helpers.contracts builtins hir)
                []
                None
                None
            |> Helpers.get

        let forgedPath = Path.Combine(root, "forged-republish.bki")

        let emitted =
            Projection.emit
                (CompilationHost.projectionSigner ())
                forgedPath
                { baseline with
                    // The forgery also carries the producer's interfaces and member
                    // declaration, so its only defect is the republished
                    // conformance itself.
                    Declarations =
                        baseline.Declarations
                        @ [ producerMember ]
                        @ (Projection.declarations kern
                           |> List.filter (fun declaration ->
                               match declaration.Shape with
                               | InterfaceDeclaration _ -> true
                               | _ -> false))
                    Conformances = baseline.Conformances @ [ producerConformance ]
                    Generics = baseline.Generics @ [ producerCapsule ]
                    Targets = [ Projection.targetOverlay (Target.admittedHost () |> Helpers.get).Triple 64 [] ] }

        // The producer side refuses to sign the republication; bundle
        // verification applies the same ownership rule when loading.
        match emitted with
        | Error(VerificationFailed message) -> Assert.Contains("BKI242", message)
        | other -> failwithf "a bundle that republishes the producer's conformance was signed: %A" other

        File.Delete producerSource
        File.Delete intermediateSource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes consumer)
                [ StableKey.create "iface-kern" |> Helpers.get, Path.Combine(output, "iface-kern.bki"), true
                  StableKey.create "iface-mem" |> Helpers.get, Path.Combine(output, "iface-mem.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    // Capsules close over what their own bodies reach. With N conformances of
    // one generic-slot interface, each member capsule holds only its own
    // definition, so total capsule content stays linear in N even when a
    // public generic dispatches through the slot.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generic slot member capsules stay linear in the number of conformances``() =
        let count = 16

        let conformances =
            [ for index in 1..count ->
                  $"export struct T{index} {{ V: i32; }} conform T{index} to Show {{ func Show[W](self, change sink: W) requires W: Sink {{ W.Put(change sink, self.V + {index}); }} }}" ]
            |> String.concat " "

        let producer =
            "module Wide; export interface Sink { func Put(change self, value: i32); } export interface Show { func Show[W](self, change sink: W) requires W: Sink; } "
            + conformances
            + " conform i32 to Show { func Show[W](self, change sink: W) requires W: Sink { W.Put(change sink, self); } } export func Format[T, W](value: T, change sink: W) requires T: Show, W: Sink { value.Show(change sink); }"

        let consumer =
            "module Main; import Wide.{Sink, Show, Format, T16}; struct Tally { Total: i32; } conform Tally to Sink { func Put(change self, value: i32) { self.Total = self.Total + value; } } export func Main(): i32 { var tally = Tally { Total: 0 }; Format(T16 { V: 10 }, change tally); Format(16, change tally); return tally.Total; }"

        let root = Helpers.tempSourcePackage consumer
        let producerRoot = Path.Combine(root, "wide")
        Directory.CreateDirectory(Path.Combine(producerRoot, "src")) |> ignore
        File.WriteAllText(Path.Combine(producerRoot, "src", "wide.buk"), producer)

        File.WriteAllText(
            Path.Combine(producerRoot, "buk.toml"),
            "[package]\nname = \"iface-wide\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nwide = { path = \"wide\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let bundle =
            Projection.openBundle (Path.Combine(output, "iface-wide.bki"))
            |> Result.bind (
                Projection.authenticate
                    (CompilationHost.projectionTrust ())
                    (StableKey.create "iface-wide" |> Helpers.get)
                    CompilationHost.projectionCohort
            )
            |> Result.bind Projection.verify
            |> Helpers.get

        let capsules =
            Projection.declarations bundle
            |> List.choose _.GenericCapsule
            |> List.distinct
            |> List.map (fun hash ->
                Projection.loadGeneric hash CompilationHost.projectionCohort bundle
                |> Helpers.get
                |> Projection.capsuleFacts)

        let memberCapsules =
            capsules
            |> List.filter (fun capsule -> (StableKey.value capsule.DefinitionKey).Contains("/conformance/"))

        Assert.Equal(count + 1, memberCapsules.Length)

        for capsule in memberCapsules do
            Assert.Equal<StableKey list>([ capsule.DefinitionKey ], capsule.Definitions |> List.map _.DefinitionKey)

        // Format reaches the slot, not every implementation of it.
        let format =
            capsules
            |> List.find (fun capsule -> (StableKey.value capsule.DefinitionKey).EndsWith("/Format"))

        Assert.Equal<StableKey list>([ format.DefinitionKey ], format.Definitions |> List.map _.DefinitionKey)

        Assert.Equal(count + 2, capsules |> List.sumBy (fun capsule -> capsule.Definitions.Length))
