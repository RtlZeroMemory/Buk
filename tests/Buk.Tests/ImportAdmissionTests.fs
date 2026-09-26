// What this file is:
// Session import admission tests. `ImportAdmissionTests` is one xUnit class.
// What it does:
// Drives ImportAdmission directly over fixture bundles (sharing, per-consumer handles, byte flips after
// admission, forged and wrongly addressed bundles, concurrent consumers, distinct charging) and checks
// the session owners end to end: a numeric-policy session charges exactly its distinct bundles, and a
// shared session never lends one root's authority to another.
// Why and how:
// Each test owns its session, files and memo, so results do not depend on other tests that share the
// process-wide memo. Bundle sizes for the numeric-policy expectation come from an independent
// compilation of every (package, target) library into a kept staging directory.
namespace Buk.Tests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

module private ImportAdmissionFixture =
    let queries () =
        QueryExecutor(QueryLimits.defaults, measure = true)

    let free (_: string) (_: int64) = Ok()

    let admit session queries path =
        ImportAdmission.admit
            session
            queries
            free
            ProjectionFixture.verifier
            ProjectionFixture.package
            ProjectionFixture.cohort
            path

    let calls (queries: QueryExecutor) name =
        queries.PhaseRecords()
        |> List.tryFind (fun phase -> phase.Name = name)
        |> Option.map _.CallCount
        |> Option.defaultValue 0L

    let hits queries = calls queries "import-admission-hit"
    let misses queries = calls queries "import-admission-miss"

    let copy (path: string) name =
        let target = Path.Combine(Path.GetDirectoryName path, name)
        File.Copy(path, target)
        target

    // A section a consumer reads lazily after admission: the fixture's generic capsule.
    let capsule bundle =
        Projection.declarations bundle |> List.pick _.GenericCapsule

    let write root (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    // memo-trusted declares a trusted primitive, so compiling it needs its root's grant.
    let trustedLibrary root =
        write
            root
            "trusted/buk.toml"
            "[package]
name = \"memo-trusted\"
kind = \"library\"
root = \"src\"
"

        write
            root
            "trusted/src/trusted.buk"
            "module Memo.Trusted; export trusted func Boundary(value: i32): i32 { return value; }"

        Path.Combine(root, "trusted", "src", "trusted.buk")

    // An executable root named `name` that imports memo-trusted; grants are scoped to it.
    let trustedApp root name =
        write
            root
            $"{name}/buk.toml"
            $"[package]
name = \"{name}\"
kind = \"executable\"
root = \"src\"
entry = \"src/main.buk\"
[dependencies]
trusted = {{ path = \"../trusted\" }}
"

        write
            root
            $"{name}/src/main.buk"
            "module Main; import Memo.Trusted.{Boundary}; export func Main(): i32 { return 42; }"

        Path.Combine(root, name, "buk.toml")

    let library root name (dependencies: string list) (source: string) =
        let entries =
            dependencies
            |> List.map (fun dependency -> $"{dependency} = {{ path = \"../{dependency}\" }}\n")
            |> String.concat ""

        let section =
            if dependencies.IsEmpty then
                ""
            else
                "[dependencies]\n" + entries

        write root $"{name}/buk.toml" $"[package]\nname = \"{name}\"\nkind = \"library\"\nroot = \"src\"\n{section}"

        write root $"{name}/src/main.buk" source
        Path.Combine(root, name, "buk.toml")

[<Trait("Slice", "projection")>]
type ImportAdmissionTests() =

    [<Fact; Trait("Category", "Projection")>]
    member _.``a session admits identical bytes once and gives each consumer its own handle``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()
            let copied = ImportAdmissionFixture.copy bundlePath "copy.bki"

            let first = ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get
            let second = ImportAdmissionFixture.admit session queries copied |> Helpers.get

            // The copy is the same image under the same inputs: one admission, one hit.
            Assert.Equal(1, ImportAdmission.count session)
            Assert.Equal(1L, ImportAdmissionFixture.misses queries)
            Assert.Equal(1L, ImportAdmissionFixture.hits queries)
            Assert.Equal<DeclarationContract list>(Projection.declarations first, Projection.declarations second)
            Assert.Equal(Projection.publicContract first, Projection.publicContract second)
            Assert.False(obj.ReferenceEquals(first, second))

            // Observations are per consumer: a lazy read by one handle is invisible to the other.
            let before = Projection.loadedSections second
            Assert.Equal<string list>(before, Projection.loadedSections first)
            let hash = ImportAdmissionFixture.capsule first

            Projection.loadGeneric hash ProjectionFixture.cohort first
            |> Helpers.get
            |> ignore

            Assert.Contains($"generics/{ContentHash.value hash}", Projection.loadedSections first)
            Assert.NotEqual<string list>(before, Projection.loadedSections first)
            Assert.Equal<string list>(before, Projection.loadedSections second)

            // The shared admission owns its image: deleting every file leaves later reads intact.
            File.Delete bundlePath
            File.Delete copied

            Projection.loadGeneric hash ProjectionFixture.cohort second
            |> Helpers.get
            |> ignore)

    // Capsule verification outcomes are kept per admission (decision WB1): a second consumer
    // receives the same outcome and the same section observations as a fresh verification.
    [<Fact; Trait("Category", "Projection")>]
    member _.``a capsule verified once per admission reaches every consumer with its observations``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()
            let copied = ImportAdmissionFixture.copy bundlePath "copy.bki"
            let first = ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get
            let second = ImportAdmissionFixture.admit session queries copied |> Helpers.get
            Assert.True(obj.ReferenceEquals(Projection.admission first, Projection.admission second))
            let hash = ImportAdmissionFixture.capsule first
            let before = Projection.loadedSections second

            let fresh =
                Projection.loadGeneric hash ProjectionFixture.cohort first |> Helpers.get

            let shared =
                Projection.loadGeneric hash ProjectionFixture.cohort second |> Helpers.get

            Assert.Equal(Projection.capsuleFacts fresh, Projection.capsuleFacts shared)
            // The second consumer received the kept outcome, not a second verification.
            Assert.True(obj.ReferenceEquals(Projection.capsuleFacts fresh, Projection.capsuleFacts shared))
            // The shared outcome records exactly the sections the verification observed.
            Assert.Equal<string list>(Projection.loadedSections first, Projection.loadedSections second)
            Assert.Contains($"generics/{ContentHash.value hash}", Projection.loadedSections second)
            Assert.NotEqual<string list>(before, Projection.loadedSections second)

            // The expected cohort is part of the key: a wrong one fails, and never masks the right one.
            match Projection.loadGeneric hash "another-cohort" second with
            | Error(WrongCohort _) -> ()
            | other -> failwith $"expected a cohort mismatch, got {other}"

            Projection.loadGeneric hash ProjectionFixture.cohort second
            |> Helpers.get
            |> ignore

            // A failure that observed the capsule section replays that observation too: a third
            // consumer whose first load names the wrong cohort records the section it read.
            let third = ImportAdmissionFixture.admit session queries copied |> Helpers.get

            let thirdBefore = Projection.loadedSections third
            Assert.DoesNotContain($"generics/{ContentHash.value hash}", thirdBefore)

            match Projection.loadGeneric hash "another-cohort" third with
            | Error(WrongCohort _) -> ()
            | other -> failwith $"expected a cohort mismatch, got {other}"

            Assert.Contains($"generics/{ContentHash.value hash}", Projection.loadedSections third)

            // A load that finds no section is the same failure for every consumer and records nothing.
            let missing = ContentHash.ofString "no such capsule"

            let failure consumer =
                match Projection.loadGeneric missing ProjectionFixture.cohort consumer with
                | Error problem -> problem
                | Ok _ -> failwith "a capsule outside the bundle loaded"

            let observed = Projection.loadedSections second
            let firstMissing = failure first
            Assert.Equal(firstMissing, failure second)
            Assert.Equal(MissingSection $"generics/{ContentHash.value missing}", firstMissing)
            Assert.Equal<string list>(observed, Projection.loadedSections second))

    // The staged disposition-copy query builds its tables once and must answer every root
    // exactly as a query built for that root alone.
    [<Fact; Trait("Category", "Projection")>]
    member _.``a staged disposition-copy query answers each root as a fresh query does``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()
            let bundle = ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get
            let declarations = Projection.declarations bundle
            let applications = Projection.typeApplications bundle
            let arrays = Projection.fixedArrays bundle

            let roots =
                (declarations |> List.map _.DeclarationKey)
                @ (applications |> List.map _.TypeKey)
                @ (arrays |> List.map _.TypeKey)

            Assert.NotEmpty roots

            let staged =
                ProjectionTypeIndex.projectedDispositionCopyUnder declarations applications arrays CopyBounds.concrete

            for root in roots @ List.rev roots do
                Assert.Equal(
                    ProjectionTypeIndex.projectedDispositionCopyUnder
                        declarations
                        applications
                        arrays
                        CopyBounds.concrete
                        root,
                    staged root
                ))

    [<Fact; Trait("Category", "Projection")>]
    member _.``bytes changed after admission are admitted afresh and never served shared``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()
            let genuine = File.ReadAllBytes bundlePath

            ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get |> ignore

            // One flipped payload byte: its section hash no longer matches the signed directory.
            let flipped = Array.copy genuine
            let index = flipped.Length - 1
            flipped[index] <- flipped[index] ^^^ 0x01uy
            File.WriteAllBytes(bundlePath, flipped)

            match ImportAdmissionFixture.admit session queries bundlePath with
            | Error(InfrastructureFailure message) -> Assert.Contains("mismatch", message)
            | result -> failwithf "a flipped byte was served from the shared admission: %A" result

            // A recomputed section hash cannot forge the signed manifest either.
            File.WriteAllBytes(bundlePath, genuine)

            ProjectionFixture.rewriteSection bundlePath "declarations" (fun bytes ->
                bytes[0] <- bytes[0] ^^^ 0x20uy
                bytes)
            |> ignore

            match ImportAdmissionFixture.admit session queries bundlePath with
            | Error(InfrastructureFailure message) -> Assert.Contains("BKI302", message)
            | result -> failwithf "a rewritten section was served from the shared admission: %A" result

            // Rejections never count as admissions; the genuine bytes still hit their own admission.
            File.WriteAllBytes(bundlePath, genuine)
            ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get |> ignore
            Assert.Equal(1, ImportAdmission.count session)
            Assert.Equal(3L, ImportAdmissionFixture.misses queries)
            Assert.Equal(1L, ImportAdmissionFixture.hits queries))

    [<Fact; Trait("Category", "Projection")>]
    member _.``trust package and cohort each separate admissions and forged bundles are never admitted``() =
        ProjectionFixture.withBundle (fun root bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()
            ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get |> ignore

            let admitAs trust package cohort path =
                ImportAdmission.admit session queries ImportAdmissionFixture.free trust package cohort path

            let _, otherVerifier = ProjectionAuthority.createEphemeral ()

            // The retained admission is exact for its inputs only; each other input re-admits and fails.
            match admitAs otherVerifier ProjectionFixture.package ProjectionFixture.cohort bundlePath with
            | Error(InfrastructureFailure message) -> Assert.Contains("BKI404", message)
            | result -> failwithf "another trust key reused the admission: %A" result

            match
                admitAs ProjectionFixture.verifier (ProjectionFixture.key "other") ProjectionFixture.cohort bundlePath
            with
            | Error(InfrastructureFailure message) -> Assert.Contains("BKI402", message)
            | result -> failwithf "another package reused the admission: %A" result

            match admitAs ProjectionFixture.verifier ProjectionFixture.package "other-cohort" bundlePath with
            | Error(InfrastructureFailure message) -> Assert.Contains("BKI403", message)
            | result -> failwithf "another cohort reused the admission: %A" result

            // A bundle signed by a foreign key is rejected and leaves nothing behind.
            let foreignSigner, _ = ProjectionAuthority.createEphemeral ()
            let forged = Path.Combine(root, "forged.bki")

            Projection.emit foreignSigner forged (ProjectionFixture.input ())
            |> Helpers.get
            |> ignore

            match ImportAdmissionFixture.admit session queries forged with
            | Error(InfrastructureFailure message) -> Assert.Contains("BKI404", message)
            | result -> failwithf "a forged bundle was admitted: %A" result

            Assert.Equal(1, ImportAdmission.count session)

            let identity trust package cohort =
                Projection.readImage bundlePath
                |> Helpers.get
                |> Projection.admissionInputs trust package cohort
                |> Projection.admissionIdentity

            let baseline =
                identity ProjectionFixture.verifier ProjectionFixture.package ProjectionFixture.cohort

            for variant in
                [ identity otherVerifier ProjectionFixture.package ProjectionFixture.cohort
                  identity ProjectionFixture.verifier (ProjectionFixture.key "other") ProjectionFixture.cohort
                  identity ProjectionFixture.verifier ProjectionFixture.package "other-cohort" ] do
                Assert.NotEqual(baseline, variant))

    [<Fact; Trait("Category", "Projection")>]
    member _.``a consumer for another target is still rejected by its own overlay check on a shared admission``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()
            let host = Target.admittedHost () |> Helpers.get

            let other =
                Target.admittedTargets |> List.find (fun target -> target.Triple <> host.Triple)

            let hostConsumer =
                ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get

            let otherConsumer =
                ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get

            Assert.Equal(1L, ImportAdmissionFixture.hits queries)

            // The fixture bundle carries only the host overlay. Target is a consumer-side fact:
            // the host consumer selects it, while the other target's consumer of the same shared
            // admission is refused by loadTarget exactly as it would be without sharing.
            let hash = Projection.targetHashes hostConsumer |> List.exactlyOne
            Projection.loadTarget hash host.Triple hostConsumer |> Helpers.get |> ignore

            match Projection.loadTarget hash other.Triple otherConsumer with
            | Error(WrongTarget message) -> Assert.Contains("BKI501", message)
            | result -> failwithf "a shared admission lent the host overlay to %s: %A" other.Triple result

            let fresh =
                Projection.openBundle bundlePath
                |> Result.bind (
                    Projection.authenticate
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                )
                |> Result.bind Projection.verify
                |> Helpers.get

            match Projection.loadTarget hash other.Triple fresh with
            | Error(WrongTarget _) -> ()
            | result -> failwithf "an unshared admission accepted %s: %A" other.Triple result)

    [<Fact; Trait("Category", "Projection")>]
    member _.``concurrent consumers of one session share one admission and keep their own handles``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let consumers = 8
            use start = new Barrier(consumers)

            let handles =
                [| for _ in 1..consumers ->
                       Task.Run(fun () ->
                           let queries = ImportAdmissionFixture.queries ()
                           start.SignalAndWait()
                           ImportAdmissionFixture.admit session queries bundlePath |> Helpers.get) |]
                |> Task.WhenAll
                |> _.Result

            Assert.Equal(1, ImportAdmission.count session)

            // Every consumer holds a distinct handle on the one admission.
            for later in 1 .. consumers - 1 do
                for earlier in 0 .. later - 1 do
                    Assert.False(obj.ReferenceEquals(handles[later], handles[earlier]))

            // ...and every handle continues from the one published admission.
            for handle in handles do
                Assert.True(obj.ReferenceEquals(Projection.admission handle, Projection.admission handles[0]))

            let hash = ImportAdmissionFixture.capsule handles[0]
            let before = Projection.loadedSections handles[1]

            Projection.loadGeneric hash ProjectionFixture.cohort handles[0]
            |> Helpers.get
            |> ignore

            Assert.Equal<string list>(before, Projection.loadedSections handles[1]))

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``a rejected identity is rejected once per session and charged once``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()

            ProjectionFixture.rewriteSection bundlePath "declarations" (fun bytes ->
                bytes[0] <- bytes[0] ^^^ 0x20uy
                bytes)
            |> ignore

            let charge identity bytes =
                queries.ChargeDistinctWork("imported-bytes", QueryLimits.defaults.MaxImportedBytes, identity, bytes)
                |> CompilerFailure.ofQueryResult

            let admit () =
                ImportAdmission.admit
                    session
                    queries
                    charge
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    bundlePath

            let outcomes =
                queries.Evaluate(
                    QueryKey.create<string list> "rejections",
                    CancellationToken.None,
                    (fun () ->
                        [ admit (); admit () ]
                        |> List.map (function
                            | Error(InfrastructureFailure message) -> message
                            | result -> failwithf "a rewritten bundle was admitted: %A" result)
                        |> Ok),
                    fun values -> ContentHash.ofString (String.concat "|" values)
                )
                |> Helpers.get

            // The second consumer receives the first rejection without admitting the bytes again,
            // and the session charges the rejected identity once.
            Assert.Equal(1, List.distinct outcomes |> List.length)
            Assert.Contains("BKI302", outcomes.Head)
            Assert.Equal(1L, ImportAdmissionFixture.misses queries)
            Assert.Equal(1L, ImportAdmissionFixture.hits queries)
            Assert.Equal(0, ImportAdmission.count session)

            Assert.Equal(
                Some(FileInfo(bundlePath).Length),
                queries.Statistics().RequestWork |> Map.tryFind "imported-bytes"
            ))

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``a refused charge admits nothing``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()

            let refused =
                { Key = "imports"
                  Limit = "imported-bytes"
                  Maximum = 0
                  Observed = FileInfo(bundlePath).Length }

            let refuse (_: string) (_: int64) = Error(CompilationCapacity refused)

            match
                ImportAdmission.admit
                    session
                    queries
                    refuse
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    bundlePath
            with
            | Error(CompilationCapacity capacity) -> Assert.Equal(refused, capacity)
            | result -> failwithf "a refused charge still admitted the bundle: %A" result

            Assert.Equal(0L, ImportAdmissionFixture.misses queries)
            Assert.Equal(0L, ImportAdmissionFixture.hits queries)
            Assert.Equal(0, ImportAdmission.count session))

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``an aggregate session charges each distinct admission once``() =
        ProjectionFixture.withBundle (fun _ bundlePath ->
            let session = ImportAdmission.create ()
            let queries = ImportAdmissionFixture.queries ()
            let copied = ImportAdmissionFixture.copy bundlePath "copy.bki"

            let charge identity bytes =
                queries.ChargeDistinctWork("imported-bytes", QueryLimits.defaults.MaxImportedBytes, identity, bytes)
                |> CompilerFailure.ofQueryResult

            let admit path =
                ImportAdmission.admit
                    session
                    queries
                    charge
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> Result.map ignore

            queries.Evaluate(
                QueryKey.create<int> "admissions",
                CancellationToken.None,
                (fun () ->
                    [ bundlePath; copied; bundlePath ]
                    |> List.map admit
                    |> List.iter (fun result -> Assert.Equal(Ok(), result))

                    Ok 0),
                ContentHash.ofString << string
            )
            |> Helpers.get
            |> ignore

            Assert.Equal(
                Some(FileInfo(bundlePath).Length),
                queries.Statistics().RequestWork |> Map.tryFind "imported-bytes"
            ))

    [<Fact; Trait("Category", "Native"); Trait("Category", "Query")>]
    member _.``a numeric-policy session charges exactly its distinct bundles on cold and warm memos``() =
        let root = Helpers.testArtifactRoot "import-once-policy"

        ImportAdmissionFixture.library root "base" [] "module Base; export func Seed(): i32 { return 2; }"
        |> ignore

        ImportAdmissionFixture.library
            root
            "left"
            [ "base" ]
            "module Left; import Base.{Seed}; export func Left(): i32 { return Seed() + 1; }"
        |> ignore

        ImportAdmissionFixture.library
            root
            "right"
            [ "base" ]
            "module Right; import Base.{Seed}; export func Right(): i32 { return Seed() + 2; }"
        |> ignore

        ImportAdmissionFixture.library
            root
            "top"
            [ "left"; "right" ]
            "module Top; import Left.{Left}; import Right.{Right}; export func Top(): i32 { return Left() + Right(); }"
        |> ignore

        // Independent sizes of every distinct (package, target) bundle the session admits.
        let linker = CompilationHost.findLinker () |> Option.get
        let toolchain = CompilationHost.toolchainIdentity linker
        let staging = Path.Combine(root, "expected")

        let expected =
            [ for package in [ "base"; "left"; "right"; "top" ] do
                  let manifest = Path.Combine(root, package, "buk.toml")

                  for triple in Target.admittedTargets |> List.map _.Triple do
                      let snapshot =
                          NumericPolicyService.loadNumericPolicyTarget
                              CancellationToken.None
                              QueryLimits.defaults
                              toolchain
                              manifest
                              triple
                          |> fst
                          |> Helpers.get

                      let output = Path.Combine(staging, package, triple)
                      Directory.CreateDirectory output |> ignore

                      let work =
                          CompilationHost.compilationWork CancellationToken.None QueryLimits.defaults

                      let _, _, compile =
                          PackageCompilation.libraryCompiler (LibraryCompilationMemo.create 0) work snapshot output

                      compile snapshot |> Helpers.get |> ignore
                      FileInfo(Path.Combine(output, package + ".bki")).Length ]
            |> List.sum

        let report () =
            Service.numericPolicy root true |> Helpers.get

        let cold = report ()
        Assert.True(cold.Compliant, sprintf "%A" cold.Qualifications)
        Assert.Equal(8, cold.Qualifications.Length)
        Assert.Equal(expected, cold.ImportedBytes)

        // The process memo is warm now; replayed traces charge the same distinct admissions.
        let warm = report ()
        Assert.Equal(cold, warm)

        // The same through an isolated memo, so the second session provably replays: the
        // replayed traces charge exactly the admissions the cold session charged.
        let memo = LibraryCompilationMemo.create 16
        let host = Target.admittedHost () |> Helpers.get

        let session aggregate =
            let manifest = Path.Combine(root, "top", "buk.toml")

            let snapshot =
                NumericPolicyService.loadNumericPolicyTarget
                    CancellationToken.None
                    QueryLimits.defaults
                    toolchain
                    manifest
                    host.Triple
                |> fst
                |> Helpers.get

            let work =
                { CompilationHost.compilationWorkMeasured CancellationToken.None QueryLimits.defaults true with
                    BoundAggregateWork = aggregate }

            let output = Path.Combine(root, "replay", Guid.NewGuid().ToString("N"))
            Directory.CreateDirectory output |> ignore
            let _, _, compile = PackageCompilation.libraryCompiler memo work snapshot output
            compile snapshot |> Helpers.get |> ignore

            let hits =
                work.Queries.PhaseRecords()
                |> List.filter (fun phase -> phase.Name = "library-cache-hit")
                |> List.sumBy _.CallCount

            hits, work.Queries.Statistics().RequestWork |> Map.tryFind "imported-bytes"

        let coldHits, coldBytes = session true
        let warmHits, warmBytes = session true
        Assert.Equal(0L, coldHits)
        Assert.Equal(4L, warmHits)
        Assert.True(coldBytes.IsSome)
        Assert.Equal(coldBytes, warmBytes)

        // An ordinary (non-aggregate) session admits the same bundles and charges nothing.
        let _, ordinaryBytes = session false
        Assert.Equal(None, ordinaryBytes)

    [<Fact; Trait("Category", "Native"); Trait("Category", "FFI")>]
    member _.``a shared session never lends one root's authority to another root``() =
        let root = Helpers.testArtifactRoot "import-once-authority"
        let librarySource = ImportAdmissionFixture.trustedLibrary root
        let granted = ImportAdmissionFixture.trustedApp root "granted-app"
        let ungranted = ImportAdmissionFixture.trustedApp root "ungranted-app"

        Service.grantResolvedAuthority granted [ "memo-trusted" ]
        |> Helpers.get
        |> ignore

        let target = Target.admittedHost () |> Helpers.get

        let toolchain =
            CompilationHost.findLinker () |> Option.get |> CompilationHost.toolchainIdentity

        let memo = LibraryCompilationMemo.create 8

        let work =
            { CompilationHost.compilationWork CancellationToken.None QueryLimits.defaults with
                BoundAggregateWork = true }

        let compileTrusted manifest output =
            let app = Loader.load manifest target "release" toolchain |> Helpers.get
            let library = app.Dependencies |> List.exactlyOne |> snd
            let staging = Path.Combine(root, output)
            Directory.CreateDirectory staging |> ignore
            let _, _, compile = PackageCompilation.libraryCompiler memo work app staging
            compile library

        compileTrusted granted "granted-out" |> Helpers.get |> ignore
        let admitted = ImportAdmission.count work.Imports
        Assert.True(admitted > 0)

        // The ungranted root shares the session's admissions and memo but not the grant.
        match compileTrusted ungranted "ungranted-out" with
        | Error(PackageDiagnostics([ source ], [ diagnostic ])) ->
            Assert.Equal(librarySource, source.SourceFile)
            Assert.Equal("PRJ032", diagnostic.Id)
        | result -> failwithf "expected PRJ032 for the ungranted root, got %A" result

        // The failed compilation retained nothing in the session.
        Assert.Equal(admitted, ImportAdmission.count work.Imports)
