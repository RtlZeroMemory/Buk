// What this file is:
// Failure-set normalization contract tests.
// What it does:
// Checks canonical identity, flattening, Never elimination and generic collapse.
// Why and how:
// Source fixtures use ordinary declaration binding and independent HIR checking;
// no assertion treats compilation as evidence of native cleanup behavior.
namespace Buk.Tests

open System
open Buk.Semantics
open Buk.Base
open Buk.Compiler
open Buk.Project
open System.IO
open System.Text
open Xunit

[<Trait("Slice", "semantics")>]
type FailureSetTests() =
    let bind source =
        Helpers.bindKernelFixture
            (Helpers.semanticContext ())
            ("module Main; export union Never {} enum A { One } enum B { Two } " + source)
        |> Helpers.get

    let failure name (program: ExecutableProgram) =
        program.Module.Functions
        |> List.find (fun function' -> function'.Name = name)
        |> _.FailureType
        |> Option.get

    [<Fact>]
    member _.``sets flatten and canonicalize independent of source order``() =
        let program =
            bind
                "func Left(): i32 fails A | B { return 42; } func Right(): i32 fails B | (A | B) { return 42; } export func Main(): i32 { return 42; }"

        Assert.Equal(failure "Left" program, failure "Right" program)

        let definition =
            program.Module.Types
            |> List.find (fun definition -> definition.TypeId = failure "Left" program)

        match definition.Kind with
        | FailureSetType members ->
            Assert.Equal(2, members.Length)

            Assert.Equal<Buk.Base.TypeId list>(
                members,
                definition.Cases |> List.map (fun case -> Assert.Single(case.Fields).Type)
            )

            let keys =
                members |> List.map (fun member' -> program.Module.StableTypeKeys[member'])

            Assert.Equal<string list>(List.sort keys, keys)
        | _ -> failwith "a distinct pair did not retain its failure-set representation"

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins (Helpers.semanticContext ()))
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-deleted generic sets collapse and reorder in a consumer``() =
        let source =
            "module Main; import Failures.{A, Forward}; enum B { Two } export func Main(): i32 { let first = Forward[A]() catch { _ => 20, }; let second = Forward[B]() catch { _ => 22, }; return first + second; }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "failures")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "failures.buk")

        File.WriteAllText(
            librarySource,
            "module Failures; export enum A { One } func ReadA(): i32 fails A { fail A.One; } export func Forward[E](): i32 fails E | A { return try ReadA(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"failure-sets\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nfailures = { path = \"failures\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "failure-sets" |> Helpers.get, Path.Combine(output, "failure-sets.bki"), true ]
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-deleted capsules keep explicit arm selections for duplicate checks``() =
        let source =
            "module Main; import Failures.{A, Handle, Partial}; enum B { Two } export func Main(): i32 { let distinct = Handle[B](); let collapsed = Partial[A]() catch { _ => 7, }; let open = Partial[B]() catch { _ => 7, }; return distinct + collapsed + open; }"

        let root = Helpers.tempSourcePackage source
        let library = Path.Combine(root, "failures")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "failures.buk")

        File.WriteAllText(
            librarySource,
            "module Failures; export enum A { One } func Read[E](): i32 fails E | A { fail A.One; } export func Handle[E](): i32 { return Read[E]() catch { error: E => 1, error: A => 2, }; } export func Partial[E](): i32 fails E { return try (Read[E]() catch { error: A => 20, }); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"failure-sets\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\nfailures = { path = \"failures\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))

        let published =
            [ StableKey.create "failure-sets" |> Helpers.get, Path.Combine(output, "failure-sets.bki"), true ]

        let host = Target.admittedHost () |> Helpers.get

        let compiled =
            Service.compilePublishedSourceFree host (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) published
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        // With E = A the capsule's explicit `error: E` and `error: A` arms select one member.
        let duplicate =
            "module Main; import Failures.{A, Handle}; export func Main(): i32 { return Handle[A](); }"

        match
            Service.compilePublishedSourceFree host (SourceFileId.create 2) (Encoding.UTF8.GetBytes duplicate) published
        with
        | Error(ConsumerDiagnostics diagnostics) ->
            let problem =
                Assert.Single(diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM415"))

            Assert.Contains("'Failures.Handle' is instantiated with [", problem.Message)
            Assert.True(problem.Range.IsSome)
        | Error failure -> failwithf "unexpected source-free duplicate-arm failure: %A" failure
        | Ok _ -> failwith "a source-free instantiation lost its now-duplicate explicit arm"

    [<Fact>]
    member _.``HIR re-proves each typed arm selection from its pattern``() =
        let program =
            bind
                "func Read(): i32 fails A | B { fail A.One; } export func Main(): i32 { return Read() catch { error: A => 40, error: B => 2, }; }"

        let lowered = Hir.lower program
        let builtins = Helpers.builtins (Helpers.semanticContext ())

        let selections (body: HirBody) =
            body.Statements
            |> List.collect (function
                | HirReturn(_, { Kind = HirCatch(_, _, { Kind = HirMatch(_, _, arms, _) }, _) }, _) ->
                    arms |> List.map _.Selection
                | _ -> [])

        let main =
            lowered.Bodies
            |> List.find (fun body -> body.FunctionId = lowered.MainFunctionId.Value)

        let written = selections main
        Assert.Equal(2, written.Length)
        Assert.True(written |> List.forall Option.isSome)
        Assert.NotEqual(written[0], written[1])
        lowered |> Hir.verify builtins |> Helpers.get |> ignore

        // Swapping the two written selections keeps every pattern but forges the facts.
        let swapped =
            let rewrite (value: HirExpression) =
                match value.Kind with
                | HirCatch(nested,
                           local,
                           ({ Kind = HirMatch(subject, subjectLocal, [ first; second ], resultLocal) } as handler),
                           result) ->
                    { value with
                        Kind =
                            HirCatch(
                                nested,
                                local,
                                { handler with
                                    Kind =
                                        HirMatch(
                                            subject,
                                            subjectLocal,
                                            [ { first with
                                                  Selection = second.Selection }
                                              { second with
                                                  Selection = first.Selection } ],
                                            resultLocal
                                        ) },
                                result
                            ) }
                | _ -> value

            { lowered with
                Bodies =
                    lowered.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main.FunctionId then
                            { body with
                                Statements =
                                    body.Statements
                                    |> List.map (function
                                        | HirReturn(local, value, origin) -> HirReturn(local, rewrite value, origin)
                                        | statement -> statement) }
                        else
                            body) }

        match Hir.verify builtins swapped with
        | Error message -> Assert.Equal("HIR087 type-ascribed arm selection does not match its pattern", message)
        | Ok _ -> failwith "a forged typed-arm selection reached MIR"

    [<Fact>]
    member _.``a missing set member is named as a type-ascribed arm``() =
        match
            Helpers.bindKernelFixture
                (Helpers.semanticContext ())
                "module Main; export union Never {} export union Result[T, E] { Ok(T), Err(E) } enum A { One } enum B { Two } func Classify(outcome: Result[i32, A | B]): i32 { return match outcome { .Ok(value) => value, .Err(error: A) => 10, }; } export func Main(): i32 { return 42; }"
        with
        | Error problems ->
            let problem =
                problems |> List.filter (fun problem -> problem.Id = "SEM065") |> Assert.Single

            Assert.Equal("match is not exhaustive: missing .Err(error: B)", problem.Message)
        | Ok _ -> failwith "a non-exhaustive member match was admitted"

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``source-deleted Result set arms select members in a consumer and a capsule``() =
        let source =
            "module Main; import Std.Kernel.{Result}; import Failures.{A, Read, Classify}; enum B { Two } func Local(outcome: Result[i32, A | B]): i32 { return match outcome { .Ok(value) => value, .Err(error: A) => 10, .Err(error: B) => 20, }; } export func Main(): i32 { let mixed: Result[i32, A | B] = attempt Read[B](false); return Local(attempt Read[B](true)) + Local(mixed) + Classify[B](attempt Read[B](true)) + Classify[B](attempt Read[B](false)); }"

        let app = Helpers.tempKernelSourcePackage source
        let root = Directory.GetParent(app).FullName
        let library = Path.Combine(root, "failures")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "src", "failures.buk"),
            "module Failures; import Std.Kernel.{Result}; export enum A { One } export func Read[E](first: bool): i32 fails E | A { if first { fail A.One; } return 6; } export func Classify[E](outcome: Result[i32, E | A]): i32 { return match outcome { .Ok(value) => value, .Err(error: A) => 3, .Err(error: E) => 0, }; }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"failure-sets\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        let manifest = Path.Combine(app, "buk.toml")
        File.AppendAllText(manifest, "failures = { path = \"../failures\" }\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        // Local arms: 10 + 6; capsule arms with E = B: 3 + 6.
        Assert.Equal(25, Helpers.run artifact.ExecutablePath)
        let written = File.ReadAllText(Path.Combine(app, "src", "main.buk"))

        for path in
            Path.Combine(app, "src", "main.buk")
            :: Path.Combine(library, "src", "failures.buk")
            :: Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel")) do
            File.Delete path

        let packages =
            [ StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true
              StableKey.create "failure-sets" |> Helpers.get, Path.Combine(output, "failure-sets.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes written)
                packages
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(25, Helpers.run executable)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``set-valued members move each cleanup-bearing payload exactly once from source and source-free``() =
        // C21: widening (E = set, single, Never), residual narrowing, a typed arm over the
        // whole E and E | F collapsing with E = F = Ticket; five tickets close exactly once.
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "failure-set-members"

        let source =
            "module Main;\nimport Std.Kernel.{Never};\nimport Std.Sync.{LoadOrder, RmwOrder};\nimport Failures.{A, Collapse, Flag, Forward, Partial, Select};\n@must_drop struct Ticket\n{\n    F: Shared[Flag];\n    @cleanup func Close(take self) { return match self { Ticket { F: f } => Mark(take f), }; }\n}\nfunc Mark(take f: Shared[Flag]) { let v = f.Get(); v.Hit.FetchAdd(1, RmwOrder.AcqRel); f.Release(); }\nfunc Hits(flag: Shared[Flag]): i32 { return flag.Get().Hit.Load(LoadOrder.Acquire); }\nfunc Closed(take ticket: Ticket, value: i32): i32 { use closing = take ticket; return value; }\nenum B { Two }\nfunc RaiseTicket(flag: Shared[Flag]): i32 fails Ticket | B { fail Ticket { F: flag.Retain() }; }\nfunc RaiseOnly(flag: Shared[Flag]): i32 fails Ticket { fail Ticket { F: flag.Retain() }; }\nfunc RaiseMixed(flag: Shared[Flag]): i32 fails Ticket | B | A { fail Ticket { F: flag.Retain() }; }\nfunc Quiet(flag: Shared[Flag]): i32 { return 16; }\nfunc Run(flag: Shared[Flag]): i32\n{\n    let first = Forward[Ticket | B](flag, RaiseTicket) catch { error: Ticket => Closed(take error, 1), error: B => 100, error: A => 100, };\n    let second = Forward[Ticket](flag, RaiseOnly) catch { error: Ticket => Closed(take error, 2), error: A => 100, };\n    let third = Partial[Ticket | B](flag, RaiseMixed) catch { error: Ticket => Closed(take error, 4), error: B => 100, };\n    let fourth = Collapse[Ticket, Ticket](flag, RaiseOnly) catch { error => Closed(take error, 8), };\n    let fifth = Select[Ticket | B](flag, RaiseMixed) catch { error: Ticket => Closed(take error, 32), error: B => 100, };\n    let sixth = Forward[Never](flag, Quiet) catch { error: A => 100, };\n    return first + second + third + fourth + fifth + sixth;\n}\nexport func Main(in storage: Allocator): i32\n{\n    use flag = Shared[Flag].Create(Flag { Hit: Atomic[i32].Create(0) }) catch { _ => panic, };\n    let paths = Run(flag);\n    return Hits(flag) * 10 + paths - 71;\n}\n"

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let sourcePath = Path.Combine(root, "src", "main.buk")
        File.WriteAllText(sourcePath, source)
        let library = Path.Combine(root, "failures")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "failures.buk")

        File.WriteAllText(
            librarySource,
            "module Failures;\nexport enum A { One }\nexport func Forward[E](flag: Shared[Flag], func read(flag: Shared[Flag]): i32 fails E): i32 fails E | A\n    requires E: MustDrop\n{\n    return try read(flag);\n}\nexport func Partial[E](flag: Shared[Flag], func read(flag: Shared[Flag]): i32 fails E | A): i32 fails E\n    requires E: MustDrop\n{\n    return try (read(flag) catch { error: A => 0, });\n}\nexport func Select[E](flag: Shared[Flag], func read(flag: Shared[Flag]): i32 fails E | A): i32 fails E\n    requires E: MustDrop\n{\n    return read(flag) catch { error: A => 0, other: E => fail other, };\n}\nexport func Collapse[E, F](flag: Shared[Flag], func read(flag: Shared[Flag]): i32 fails E): i32 fails E | F\n    requires E: MustDrop, F: MustDrop\n{\n    return try read(flag);\n}\nexport struct Flag { Hit: Atomic[i32]; }\n"
        )

        let relative package =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"failure-sets\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nkernel = { path = \""
            + Path.GetRelativePath(library, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')
            + "\" }\n"
        )

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"failure-set-members\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\n"
            + "kernel = { path = \""
            + relative "Std.Kernel"
            + "\" }\nsync = { path = \""
            + relative "Std.Sync"
            + "\" }\nfailures = { path = \"failures\" }\n"
        )

        Service.grantResolvedAuthority manifest Helpers.syncAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete sourcePath
        File.Delete librarySource

        let published =
            [ yield!
                  Helpers.syncAuthorityPackages
                  |> List.map (fun package ->
                      StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), true)
              StableKey.create "failure-sets" |> Helpers.get, Path.Combine(output, "failure-sets.bki"), true ]

        let compiled =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                published
            |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.ObjectBytes
                []
                (Path.Combine(output, "source-free"))

        Assert.Equal(42, Helpers.run executable)

    [<Fact>]
    member _.``a missing set member offers the derived From case that repairs it``() =
        let check derive =
            let source =
                $"module Main; import Std.Kernel.{{From}}; enum A {{ One }} enum B {{ Two }} {derive}union AppError {{ First(A) }} func Read(): i32 fails A | B {{ fail B.Two; }} func Run(): i32 fails AppError {{ return try Read(); }} export func Main(): i32 {{ return Run() catch {{ _ => 42, }}; }}"

            let root = Helpers.tempKernelSourcePackage source

            let report: SemanticReportV1 =
                Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

            File.ReadAllText(Path.Combine(root, "src", "main.buk")), report

        let written, report = check "@derive(From) "

        let problem =
            report.Diagnostics
            |> List.filter (fun diagnostic -> diagnostic.Id = "SEM137")
            |> Assert.Single

        Assert.Contains("'B'", problem.Message)
        Assert.Contains("'AppError'", problem.Message)

        let fix =
            report.Fixes |> List.filter (fun fix -> fix.Id = "CAN022") |> Assert.Single

        Assert.Equal(", B(B)", fix.Replacement)

        let repaired =
            Service.applySemanticFix (Encoding.UTF8.GetBytes written) fix
            |> Helpers.get
            |> Encoding.UTF8.GetString

        Assert.Contains("union AppError { First(A), B(B) }", repaired)
        let root = Helpers.tempKernelSourcePackage repaired

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // Explain names each member of the conversion plan by its declaration.
        let explained =
            Helpers.tempNamedSourcePackage
                "Buk.Std.Kernel"
                "module Std.Kernel; export interface From[S] { func From(take value: S): Self [pure, noalloc]; } enum A { One } enum B { Two } union AppError { First(A), Second(B) } conform AppError to From[A] { func From(take value: A): AppError { return AppError.First(value); } } conform AppError to From[B] { func From(take value: B): AppError { return AppError.Second(value); } } func Read(): i32 fails A | B { fail B.Two; } export func Run(): i32 fails AppError { return try Read(); }"

        let manifest = Path.Combine(explained, "buk.toml")

        File.WriteAllText(manifest, "[package]\nname = \"Buk.Std.Kernel\"\nkind = \"library\"\nroot = \"src\"\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let explanation = Service.semanticExplanation "failure" manifest |> Helpers.get
        Assert.True(explanation.Diagnostics.IsEmpty, Service.renderSemanticExplanation false explanation)

        let plans =
            explanation.Explanations
            |> List.collect _.Truth
            |> List.collect (fun truth -> truth.Properties |> List.filter (fun (name, _) -> name = "conversion"))
            |> List.map snd
            |> List.filter (fun value -> value.StartsWith "members: ")

        Assert.Contains("members: A:From, B:From", plans)
        Assert.All(plans, fun plan -> Assert.DoesNotContain("TypeId", plan))

        // Without a From derive there is no single proven edit; the member is still named.
        let _, report = check ""
        Assert.Contains(report.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM137")
        Assert.DoesNotContain(report.Fixes, fun fix -> fix.Id = "CAN022")

    [<Fact; Trait("Category", "Projection")>]
    member _.``the API diff reports an added or removed set member and presents the members``() =
        let package members =
            let root =
                Helpers.tempSourcePackage (
                    "module Main; export enum A { One } export enum B { Two } export enum Third { Three } export func Read(): i32 fails "
                    + members
                    + " { fail A.One; } export func Forward[E](): i32 fails E | "
                    + members
                    + " { fail A.One; } export func Main(): i32 { return 42; }"
                )

            Path.Combine(root, "buk.toml")

        let two = package "A | B"
        let reordered = package "B | (A | B)"
        let three = package "A | B | Third"

        let property kind name (explanation: SemanticExplanationV1) =
            explanation.Truth
            |> List.find (_.Kind >> (=) kind)
            |> _.Properties
            |> List.find (fst >> (=) name)
            |> snd

        // Member order and nesting are not source-visible: the canonical sets
        // are unchanged, so the public contract is unchanged.
        let same = Service.semanticApiDifference two reordered |> Helpers.get
        Assert.Empty(same.Explanations)

        for before, after, beforeCount, afterCount in [ two, three, 2, 3; three, two, 3, 2 ] do
            let difference = Service.semanticApiDifference before after |> Helpers.get

            // Only the two signatures change; the anonymous structural set
            // contracts are not reported as separately added or removed.
            Assert.Equal<string list>([ "Forward"; "Read" ], difference.Explanations |> List.map _.Name |> List.sort)

            for changed in difference.Explanations do
                Assert.Equal("Public contract changed: failure", changed.Consequence)
                let generic = if changed.Name = "Forward" then 1 else 0
                let previous = property "previous.failure" "failure-members" changed
                let current = property "failure" "failure-members" changed
                Assert.Equal(beforeCount + generic, previous.Split(" | ").Length)
                Assert.Equal(afterCount + generic, current.Split(" | ").Length)

        let api = Service.semanticExplanation "api" two |> Helpers.get

        for name in [ "Read"; "Forward" ] do
            let explanation = api.Explanations |> List.find (_.Name >> (=) name)
            let sourceForm = property "api" "source-form" explanation
            Assert.Contains(" fails ", sourceForm)
            Assert.DoesNotContain("failure-set", sourceForm)
            Assert.Contains(" fails " + property "failure" "failure-members" explanation, sourceForm)

    [<Fact>]
    member _.``scalar failures inject into a containing set``() =
        let program =
            bind
                "func Read(): i32 fails A { fail A.One; } func Forward(): i32 fails A | B { return try Read(); } export func Main(): i32 { return Forward() catch { _ => 42, }; }"

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins (Helpers.semanticContext ()))
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``type arms handle every normalized set member``() =
        let program =
            bind
                "func Read(): i32 fails A | B { fail A.One; } export func Main(): i32 { return Read() catch { error: A => match error { A.One => 42, }, error: B => match error { B.Two => 0, }, }; }"

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins (Helpers.semanticContext ()))
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``catch merges distinct captured call failures``() =
        let program =
            bind
                "func First(): i32 fails A { return 1; } func Second(): i32 fails B { return 2; } export func Main(): i32 { return (First() + Second()) catch { error: A => 0, error: B => 0, }; }"

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins (Helpers.semanticContext ()))
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``partial catch forwards only its remaining member``() =
        let program =
            bind
                "func Read(): i32 fails A | B { fail B.Two; } func Partial(): i32 fails B { return try (Read() catch { error: A => 40, }); } export func Main(): i32 { return Partial() catch { error: B => 42, }; }"

        Assert.Equal(
            failure "Partial" program,
            (program.Module.Types |> List.find (fun definition -> definition.Name = "B")).TypeId
        )

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins (Helpers.semanticContext ()))
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``partial catch retains the outer try obligation``() =
        match
            Helpers.bind
                "module Main; enum A { One } enum B { Two } func Read(): i32 fails A | B { return 42; } func Partial(): i32 fails B { return Read() catch { error: A => 40, }; } export func Main(): i32 { return 42; }"
        with
        | Error problems ->
            Assert.Contains(problems, fun problem -> problem.Id = "SEM416" && problem.Message.Contains("partial catch"))
        | Ok _ -> failwith "a residual partial-catch edge had no marker"

    [<Fact>]
    member _.``type arms reject a nonmember``() =
        match
            Helpers.bind
                "module Main; enum A { One } enum B { Two } enum Outside { Other } func Read(): i32 fails A | B { return 42; } export func Main(): i32 { return Read() catch { error: Outside => 0, _ => 42, }; }"
        with
        | Error problems ->
            Assert.Contains(problems, fun problem -> problem.Id = "SEM386" && problem.Message.Contains("Outside"))
        | Ok _ -> failwith "a type arm selected a nonmember"

    [<Theory>]
    [<InlineData("error: A => 1, error: A => 2, error: B => 3,")>]
    [<InlineData("_ => 1, error: A => 2,")>]
    member _.``type arms preserve duplicate and unreachable coverage``(arms: string) =
        match
            Helpers.bind (
                "module Main; enum A { One } enum B { Two } func Read(): i32 fails A | B { return 42; } export func Main(): i32 { return Read() catch { "
                + arms
                + " }; }"
            )
        with
        | Error problems ->
            Assert.Contains(
                problems,
                fun problem -> problem.Message.Contains("unreachable") || problem.Message.Contains("duplicate")
            )
        | Ok _ -> failwith "a duplicate or unreachable type arm was accepted"

    [<Fact>]
    member _.``set propagation rejects a missing member by name``() =
        match
            Helpers.bind
                "module Main; enum A { One } enum B { Two } enum MissingError { Three } func Read(): i32 fails A | MissingError { return 42; } func Forward(): i32 fails A | B { return try Read(); } export func Main(): i32 { return 42; }"
        with
        | Error problems ->
            Assert.Contains(problems, fun problem -> problem.Id = "SEM385" && problem.Message.Contains("MissingError"))
        | Ok _ -> failwith "a non-subset failure set propagated"

    [<Fact>]
    member _.``Never and duplicates collapse to the member or Never``() =
        let program =
            bind
                "func Left(): i32 fails Never | A | A { return 42; } func Right(): i32 fails A { return 42; } func Empty(): i32 fails Never | Never { return 42; } export func Main(): i32 { return 42; }"

        Assert.Equal(failure "Left" program, failure "Right" program)

        let never =
            program.Module.Types |> List.find (fun definition -> definition.Name = "Never")

        Assert.Equal(never.TypeId, failure "Empty" program)

    [<Fact>]
    member _.``set shape inference agrees with explicit normalization in any member order``() =
        let program =
            bind
                "enum Third { Three } func Wide[E](func read(): i32 fails E | A): i32 { return read() catch { _ => 1, }; } func Forward(): i32 fails A | B | Third { fail A.One; } func Reversed(): i32 fails Third | (B | A) { fail A.One; } export func Main(): i32 { return Wide(Forward) + Wide(Reversed) + Wide[Third | B](Forward) + 39; }"

        let third =
            program.Module.Types |> List.find (fun definition -> definition.Name = "Third")

        let b = program.Module.Types |> List.find (fun definition -> definition.Name = "B")

        // All three calls are one application whose argument is the canonical set B | Third.
        let application = Assert.Single program.Module.FunctionApplications
        let argument = Assert.Single application.Arguments

        let definition =
            program.Module.Types
            |> List.find (fun definition -> definition.TypeId = argument)

        match definition.Kind with
        | FailureSetType members ->
            Assert.Equal<Buk.Base.TypeId Set>(set [ b.TypeId; third.TypeId ], Set.ofList members)
        | _ -> failwith "the inferred set argument is not a failure set"

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins (Helpers.semanticContext ()))
        |> Helpers.get
        |> ignore

    [<Fact>]
    member _.``generic set collapses when its argument is already a member``() =
        let program =
            bind
                "func Read[E](): i32 fails E | A { return 42; } export func Main(): i32 { return Read[A]() catch { _ => 0, }; }"

        let a = program.Module.Types |> List.find (fun definition -> definition.Name = "A")
        Assert.Single program.Module.FunctionApplications |> ignore

        let main =
            program.Module.Functions |> List.find (fun function' -> function'.Name = "Main")

        match Assert.Single(main.Body.Statements) with
        | BoundReturn(_, { Kind = BoundCatch({ Kind = BoundCall(_, failure, _, _) }, _, _, _) }, _) ->
            Assert.Equal(Some a.TypeId, failure)
        | _ -> failwith "the concrete generic call was not retained in Main"

        program
        |> Hir.lower
        |> Hir.verify (Helpers.builtins (Helpers.semanticContext ()))
        |> Helpers.get
        |> ignore
