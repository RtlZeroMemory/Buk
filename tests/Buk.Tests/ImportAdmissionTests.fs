// What this file is:
// Session import admission tests. `ImportAdmissionTests` is one xUnit class.
// What it does:
// Drives ImportAdmission directly over fixture bundles (sharing, per-consumer handles, byte flips after
// admission, forged and wrongly addressed bundles, concurrent consumers, distinct charging) and checks
// the request/process boundary (exact identity, independent observations and budgets, bounded LRU,
// hostile lazy sections and concurrency). Numeric-policy and native roots retain current authority.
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
open Microsoft.FSharp.Reflection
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

    let sharedHits queries =
        calls queries "import-admission-shared-hit"

    let session cache =
        let session = ImportAdmission.create ()
        ImportAdmission.attachCache session (Some cache)
        session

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

    let wireMemo () =
        SourceFreeDependencies.createWireMemo 134217728L 32768 1048576

    let dependency context bundle =
        SourceFreeDependencies.rehydrateSourceFreeDependency context ProjectionFixture.cohort bundle

    let freshDependency context admitted =
        dependency context (Projection.consume admitted)

    let wire demand memo dependencies =
        let queries = queries ()

        let result =
            SourceFreeDependencies.prepareWireCompilation
                memo
                SourceFreeDependencies.computedSelectionIndexes
                queries
                demand
                dependencies

        result, calls queries "import-wire-hit"

    let demand = ImportedNameSelection.empty.MemberDemand

    let wireFacts (compilation: SourceFreeCompilation) =
        { compilation with
            GenericAuthorities = [] }

    // Hostile cache-input fixtures keep the production representation private.
    // Reflection changes only named fields of the actual owner's dependency.
    let dependencyField name (dependency: SourceFreeDependency) : 'field =
        FSharpType.GetRecordFields(typeof<SourceFreeDependency>, true)
        |> Array.find (fun field -> field.Name = name)
        |> fun field -> field.GetValue dependency |> unbox<'field>

    let dependencyWith changes (dependency: SourceFreeDependency) =
        let fields = FSharpType.GetRecordFields(typeof<SourceFreeDependency>, true)
        let values = FSharpValue.GetRecordFields(dependency, true)

        for name, value in changes do
            let index = fields |> Array.findIndex (fun field -> field.Name = name)
            values[index] <- value

        FSharpValue.MakeRecord(typeof<SourceFreeDependency>, values, true)
        |> unbox<SourceFreeDependency>

    let dependencyBundle dependency : VerifiedBundle = dependencyField "Bundle" dependency
    let dependencyCatalog dependency : ImportedDeclarationCatalog = dependencyField "Catalog" dependency

[<Trait("Slice", "projection")>]
type ImportAdmissionTests() =

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``stable wire receipts replay current loads and authorities across new consumer IDs``() =
        ProjectionFixture.withBundle (fun _ path ->
            let bundle =
                ImportAdmissionFixture.admit (ImportAdmission.create ()) (ImportAdmissionFixture.queries ()) path
                |> Helpers.get

            let admitted = Projection.admission bundle
            let memo = ImportAdmissionFixture.wireMemo ()
            let required = [ ProjectionFixture.map; ProjectionFixture.cell ]

            let run memo context =
                let dependency = ImportAdmissionFixture.freshDependency context admitted

                let result, hits =
                    ImportAdmissionFixture.wire ImportAdmissionFixture.demand memo [ required, dependency ]

                dependency, Helpers.get result, hits

            let first, cold, coldHits = run (Some memo) (Helpers.semanticContext ())

            let _, advanced =
                SemanticContext.addType (ImportedTypeCatalog.context (ImportAdmissionFixture.dependencyCatalog first))

            let fresh, expected, disabledHits = run None advanced
            let current, reused, reusedHits = run (Some memo) advanced
            Assert.Equal(0L, coldHits)
            Assert.Equal(0L, disabledHits)
            Assert.Equal(1L, reusedHits)
            Assert.Equal(ImportAdmissionFixture.wireFacts expected, ImportAdmissionFixture.wireFacts reused)
            Assert.Equal<string list>(Service.dependencyLoadedSections fresh, Service.dependencyLoadedSections current)

            Assert.Equal<GenericCapsule list>(
                expected.GenericAuthorities |> List.map Projection.capsuleFacts,
                reused.GenericAuthorities |> List.map Projection.capsuleFacts
            )

            Assert.NotEmpty(reused.GenericAuthorities)
            Assert.NotSame(cold.GenericAuthorities.Head, reused.GenericAuthorities.Head)
            let untouched = ImportAdmissionFixture.freshDependency advanced admitted
            let initial = Service.dependencyLoadedSections untouched
            Assert.NotEqual<string list>(initial, Service.dependencyLoadedSections current)
            Assert.Equal<string list>(initial, Service.dependencyLoadedSections untouched)

            let contracts (compilation: SourceFreeCompilation) : ImportedContractSet =
                { Contracts = compilation.Contracts
                  TypeApplications = compilation.TypeApplications
                  FixedArrays = compilation.FixedArrays
                  Conformances = compilation.Conformances
                  Relations = compilation.Relations
                  Generics = compilation.Generics
                  GenericAuthorities = compilation.GenericAuthorities
                  CanonicalDisjointFunctionKeys = Set.empty
                  Names = ImportedNameSelection.empty }

            let typeId dependency compilation =
                ImportedTypeCatalog.prepare
                    [ ImportAdmissionFixture.dependencyCatalog dependency ]
                    (contracts compilation)
                    Set.empty
                |> ImportedTypeCatalog.tryType ProjectionFixture.cell
                |> Option.get

            Assert.NotEqual(typeId first cold, typeId current reused)
            Assert.Equal(typeId fresh expected, typeId current reused))

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``wire receipt keys cover ordered demands membership authority cohort and admission``() =
        ProjectionFixture.withBundle (fun _ path ->
            let first =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> Helpers.get

            let admitted = Projection.admission (ImportAdmissionFixture.dependencyBundle first)

            let fresh () =
                ImportAdmissionFixture.freshDependency (Helpers.semanticContext ()) admitted

            let required = [ ProjectionFixture.map; ProjectionFixture.cell ]

            let verifyChange demand required change =
                let memo = ImportAdmissionFixture.wireMemo ()
                let seed = fresh ()

                ImportAdmissionFixture.wire
                    ImportAdmissionFixture.demand
                    (Some memo)
                    [ [ ProjectionFixture.map; ProjectionFixture.cell ], seed ]
                |> fst
                |> Helpers.get
                |> ignore

                let expected =
                    ImportAdmissionFixture.wire demand None [ required, change (fresh ()) ] |> fst

                let actual, hits =
                    ImportAdmissionFixture.wire demand (Some memo) [ required, change (fresh ()) ]

                Assert.Equal(0L, hits)

                Assert.Equal(
                    expected |> Result.map ImportAdmissionFixture.wireFacts,
                    actual |> Result.map ImportAdmissionFixture.wireFacts
                )

            verifyChange
                { ImportAdmissionFixture.demand with
                    Names = Set.singleton "Changed" }
                required
                id

            verifyChange
                { ImportAdmissionFixture.demand with
                    BuiltinStatic = Set.singleton (BuiltinTypeIdentity.I32, "Changed") }
                required
                id

            verifyChange ImportAdmissionFixture.demand (List.rev required) id

            verifyChange ImportAdmissionFixture.demand required (fun dependency ->
                ImportAdmissionFixture.dependencyWith
                    [ "AuthenticatedTypeKeys", box (Set.singleton ProjectionFixture.cell) ]
                    dependency)

            verifyChange ImportAdmissionFixture.demand required (fun dependency ->
                ImportAdmissionFixture.dependencyWith [ "Cohort", box "wrong-cohort" ] dependency)

            verifyChange ImportAdmissionFixture.demand required (fun dependency ->
                ImportAdmissionFixture.dependencyWith
                    [ "Catalog", box (ImportedTypeCatalog.rehydrate (Helpers.semanticContext ()) []) ]
                    dependency)

            verifyChange ImportAdmissionFixture.demand required (fun _ ->
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> Helpers.get)

            let memo = ImportAdmissionFixture.wireMemo ()

            let slots () =
                [ [ ProjectionFixture.map ], fresh (); [ ProjectionFixture.cell ], fresh () ]

            ImportAdmissionFixture.wire ImportAdmissionFixture.demand (Some memo) (slots ())
            |> fst
            |> Helpers.get
            |> ignore

            let expected =
                ImportAdmissionFixture.wire ImportAdmissionFixture.demand None (slots () |> List.rev)
                |> fst
                |> Helpers.get

            let actual, hits =
                ImportAdmissionFixture.wire ImportAdmissionFixture.demand (Some memo) (slots () |> List.rev)

            Assert.Equal(0L, hits)

            Assert.Equal(
                ImportAdmissionFixture.wireFacts expected,
                ImportAdmissionFixture.wireFacts (Helpers.get actual)
            ))

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``wire misses failures and retention bounds preserve the last completed receipt``() =
        ProjectionFixture.withBundle (fun _ path ->
            let first =
                Service.loadSourceFreeDependency
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
                |> Helpers.get

            let admitted = Projection.admission (ImportAdmissionFixture.dependencyBundle first)

            let fresh () =
                ImportAdmissionFixture.freshDependency (Helpers.semanticContext ()) admitted

            let required = [ ProjectionFixture.map; ProjectionFixture.cell ]
            let bytes = Projection.admittedImageLength admitted

            for memo in
                [ SourceFreeDependencies.createWireMemo 0L 32768 1048576
                  SourceFreeDependencies.createWireMemo (bytes - 1L) 32768 1048576
                  SourceFreeDependencies.createWireMemo bytes 0 1048576
                  SourceFreeDependencies.createWireMemo bytes 1 1048576
                  SourceFreeDependencies.createWireMemo bytes 32768 0 ] do
                for _ in 1..2 do
                    let result, hits =
                        ImportAdmissionFixture.wire ImportAdmissionFixture.demand (Some memo) [ required, fresh () ]

                    Helpers.get result |> ignore
                    Assert.Equal(0L, hits)

            let memo = SourceFreeDependencies.createWireMemo bytes 32768 1048576

            let run required =
                ImportAdmissionFixture.wire
                    ImportAdmissionFixture.demand
                    (Some memo)
                    [ required, fresh (); required, fresh () ]

            let expected, firstHits = run required
            Helpers.get expected |> ignore
            Assert.Equal(0L, firstHits)
            Assert.Equal(1L, run required |> snd)
            Assert.Equal(0L, run (List.rev required) |> snd)
            Assert.Equal(1L, run (List.rev required) |> snd)
            Assert.Equal(0L, run required |> snd)
            Assert.Equal(1L, run required |> snd)

            // Probe the accepted retention frontier through the public owner, then
            // test its exact boundary and predecessor without exposing receipt fields.
            let minimum create =
                let fits limit =
                    let memo = create limit

                    let run () =
                        ImportAdmissionFixture.wire ImportAdmissionFixture.demand (Some memo) [ required, fresh () ]

                    run () |> fst |> Helpers.get |> ignore
                    run () |> snd = 1L

                let mutable lower = 0
                let mutable upper = 1048576
                Assert.True(fits upper)

                while upper - lower > 1 do
                    let middle = lower + (upper - lower) / 2
                    if fits middle then upper <- middle else lower <- middle

                Assert.True(fits upper)
                Assert.False(fits (upper - 1))

            minimum (fun limit -> SourceFreeDependencies.createWireMemo bytes limit 1048576)
            minimum (fun limit -> SourceFreeDependencies.createWireMemo bytes 32768 limit)
            let missing = ProjectionFixture.key "model/core/function/absent"

            for _ in 1..2 do
                let result, hits = run [ missing ]
                Assert.Equal(Error(MissingSection "declaration/model/core/function/absent"), result)
                Assert.Equal(0L, hits)

            Assert.Equal(1L, run required |> snd)

            Assert.True(
                (LibraryCompilationMemo.importReuse (LibraryCompilationMemo.create 0) (BuildRequest.ofProcess ()))
                    .Wires
                |> Option.isNone
            )

            Assert.Throws<ArgumentException>(fun () -> SourceFreeDependencies.createWireMemo -1L 1 1 |> ignore)
            |> ignore)

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``fresh work shares admitted facts while charging and allocating for its own consumers``() =
        ProjectionFixture.withBundle (fun _ path ->
            let memo = LibraryCompilationMemo.create 2

            let request () =
                let work =
                    CompilationHost.compilationWorkMeasured (BuildRequest.ofProcess ()) QueryLimits.defaults true

                LibraryCompilationMemo.attachAdmissions memo work

                let charge identity bytes =
                    work.Queries.ChargeDistinctWork(
                        "imported-bytes",
                        QueryLimits.defaults.MaxImportedBytes,
                        identity,
                        bytes
                    )
                    |> CompilerFailure.ofQueryResult

                let handles =
                    work.Queries.Evaluate(
                        QueryKey.create<VerifiedBundle list> "shared-admissions",
                        work.Cancellation,
                        (fun () ->
                            [ for _ in 1..2 ->
                                  ImportAdmission.admit
                                      work.Imports
                                      work.Queries
                                      charge
                                      ProjectionFixture.verifier
                                      ProjectionFixture.package
                                      ProjectionFixture.cohort
                                      path
                                  |> Helpers.get ]
                            |> Ok),
                        fun _ -> ContentHash.ofString "shared-admissions"
                    )
                    |> Helpers.get

                Assert.Equal(1, ImportAdmission.count work.Imports)
                Assert.Equal(1L, ImportAdmissionFixture.hits work.Queries)

                Assert.Equal(
                    Some(FileInfo(path).Length),
                    work.Queries.Statistics().RequestWork |> Map.tryFind "imported-bytes"
                )

                handles.Head, work.Queries

            let first, firstQueries = request ()
            let initial = Projection.loadedSections first
            let hash = ImportAdmissionFixture.capsule first

            let load handle =
                Projection.loadGeneric hash ProjectionFixture.cohort handle |> Helpers.get

            let firstCapsule = load first
            let second, secondQueries = request ()
            Assert.NotSame(first, second)
            Assert.Same(Projection.admission first, Projection.admission second)
            Assert.Equal(1L, ImportAdmissionFixture.misses firstQueries)
            Assert.Equal(0L, ImportAdmissionFixture.sharedHits firstQueries)
            Assert.Equal(0L, ImportAdmissionFixture.misses secondQueries)
            Assert.Equal(1L, ImportAdmissionFixture.sharedHits secondQueries)
            Assert.Equal<string list>(initial, Projection.loadedSections second)
            let secondCapsule = load second
            Assert.Same(Projection.capsuleFacts firstCapsule, Projection.capsuleFacts secondCapsule)
            Assert.Equal<string list>(Projection.loadedSections first, Projection.loadedSections second)

            let host = Target.admittedHost () |> Helpers.get

            let other =
                Target.admittedTargets |> List.find (fun target -> target.Triple <> host.Triple)

            let targetHash = Projection.targetHashes first |> List.exactlyOne
            Projection.loadTarget targetHash host.Triple first |> Helpers.get |> ignore

            match Projection.loadTarget targetHash other.Triple second with
            | Error(WrongTarget message) -> Assert.Contains("BKI501", message)
            | other -> failwithf "shared process admission lent its consumer's target: %A" other

            // Wire identity can be shared, but rehydration uses the current allocation frontier.
            let rehydrate context handle =
                ImportedTypeCatalog.rehydrate context (Projection.declarations handle)

            let firstCatalog = rehydrate (Helpers.semanticContext ()) first
            let _, advanced = SemanticContext.addType (ImportedTypeCatalog.context firstCatalog)
            let secondCatalog = rehydrate advanced second

            let importedTypes catalog handle capsule =
                let contracts =
                    { Contracts = Projection.declarations handle
                      TypeApplications = Projection.typeApplications handle
                      FixedArrays = Projection.fixedArrays handle
                      Conformances = Projection.conformances handle
                      Relations = [ ProjectionFixture.relation ]
                      Generics = [ Projection.capsuleFacts capsule ]
                      GenericAuthorities = [ capsule ]
                      CanonicalDisjointFunctionKeys = Set.empty
                      Names = ImportedNameSelection.empty }

                ImportedTypeCatalog.prepare [ catalog ] contracts Set.empty

            let firstType =
                ImportedTypeCatalog.tryType ProjectionFixture.cell (importedTypes firstCatalog first firstCapsule)
                |> Option.get

            let secondType =
                ImportedTypeCatalog.tryType ProjectionFixture.cell (importedTypes secondCatalog second secondCapsule)
                |> Option.get

            Assert.NotEqual(firstType, secondType)

            secondQueries.Release()
            let third, thirdQueries = request ()
            Assert.Same(Projection.admission first, Projection.admission third)
            Assert.Equal<string list>(initial, Projection.loadedSections third)
            Assert.Equal(1L, ImportAdmissionFixture.sharedHits thirdQueries)

            File.Delete path

            let missing =
                CompilationHost.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults

            LibraryCompilationMemo.attachAdmissions memo missing

            Assert.True(ImportAdmissionFixture.admit missing.Imports thirdQueries path |> Result.isError)

            Assert.Equal(0, ImportAdmission.count missing.Imports)
            load third |> ignore)

    [<Fact; Trait("Category", "Projection")>]
    member _.``disabled library memos do not secretly share process admissions``() =
        ProjectionFixture.withBundle (fun _ path ->
            for capacity in [ 0; LibraryCompilationMemo.configuredCapacity "bad" ] do
                let memo = LibraryCompilationMemo.create capacity

                let request () =
                    let work =
                        CompilationHost.compilationWorkMeasured (BuildRequest.ofProcess ()) QueryLimits.defaults true

                    LibraryCompilationMemo.attachAdmissions memo work

                    let handle =
                        ImportAdmissionFixture.admit work.Imports work.Queries path |> Helpers.get

                    let again =
                        ImportAdmissionFixture.admit work.Imports work.Queries path |> Helpers.get

                    Assert.Same(Projection.admission handle, Projection.admission again)
                    Assert.Equal(1L, ImportAdmissionFixture.hits work.Queries)
                    Assert.Equal(1L, ImportAdmissionFixture.misses work.Queries)
                    Assert.Equal(0L, ImportAdmissionFixture.sharedHits work.Queries)
                    handle

                Assert.NotSame(Projection.admission (request ()), Projection.admission (request ())))

    [<Fact; Trait("Category", "Projection")>]
    member _.``process admission reuse honors the host diagnostic verification policy``() =
        ProjectionFixture.withBundle (fun _ path ->
            let memo = LibraryCompilationMemo.create 2

            let request () =
                let work =
                    CompilationHost.compilationWorkMeasured (BuildRequest.ofProcess ()) QueryLimits.defaults true

                LibraryCompilationMemo.attachAdmissions memo work

                let handle =
                    ImportAdmissionFixture.admit work.Imports work.Queries path |> Helpers.get

                handle, work.Queries

            let first, _ = request ()
            let second, queries = request ()

            if Environment.GetEnvironmentVariable "BUK_LLVM_VERIFY_EACH" = "1" then
                Assert.True(
                    (LibraryCompilationMemo.importReuse memo (BuildRequest.ofProcess ())).Wires
                    |> Option.isNone
                )

                Assert.NotSame(Projection.admission first, Projection.admission second)
                Assert.Equal(1L, ImportAdmissionFixture.misses queries)
                Assert.Equal(0L, ImportAdmissionFixture.sharedHits queries)
            else
                Assert.True(
                    (LibraryCompilationMemo.importReuse memo (BuildRequest.ofProcess ())).Wires
                    |> Option.isSome
                )

                Assert.Same(Projection.admission first, Projection.admission second)
                Assert.Equal(0L, ImportAdmissionFixture.misses queries)
                Assert.Equal(1L, ImportAdmissionFixture.sharedHits queries))

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``a warm process hit charges before lookup and refuses the exact current crossing``() =
        ProjectionFixture.withBundle (fun _ path ->
            let cache = ImportAdmission.createCache 1 Int64.MaxValue
            let warm = ImportAdmissionFixture.session cache

            ImportAdmissionFixture.admit warm (ImportAdmissionFixture.queries ()) path
            |> Helpers.get
            |> ignore

            let size = FileInfo(path).Length

            let request maximum cancellation =
                let queries = ImportAdmissionFixture.queries ()
                let session = ImportAdmissionFixture.session cache
                let mutable outcome = None

                let charge identity bytes =
                    queries.ChargeDistinctWork("imported-bytes", maximum, identity, bytes)
                    |> CompilerFailure.ofQueryResult

                let evaluation =
                    queries.Evaluate(
                        QueryKey.create<int> "current-import-charge",
                        cancellation,
                        (fun () ->
                            outcome <-
                                Some(
                                    ImportAdmission.admit
                                        session
                                        queries
                                        charge
                                        ProjectionFixture.verifier
                                        ProjectionFixture.package
                                        ProjectionFixture.cohort
                                        path
                                )

                            Ok 0),
                        ContentHash.ofString << string
                    )

                session, queries, outcome, evaluation

            let refused, queries, outcome, evaluation =
                request (int size - 1) CancellationToken.None

            match outcome with
            | Some(Error(CompilationCapacity capacity)) ->
                Assert.Equal("imported-bytes", capacity.Limit)
                Assert.Equal(int size - 1, capacity.Maximum)
                Assert.Equal(size, capacity.Observed)
            | result -> failwithf "warm admission bypassed current byte crossing: %A" result

            Assert.True(Result.isError evaluation)
            Assert.Equal(0, ImportAdmission.count refused)
            Assert.Equal(0L, ImportAdmissionFixture.sharedHits queries)
            Assert.Equal(0L, ImportAdmissionFixture.misses queries)

            let accepted, acceptedQueries, acceptedOutcome, acceptedEvaluation =
                request (int size) CancellationToken.None

            Assert.True(Result.isOk acceptedEvaluation)
            Assert.True(acceptedOutcome |> Option.exists Result.isOk)
            Assert.Equal(1, ImportAdmission.count accepted)
            Assert.Equal(1L, ImportAdmissionFixture.sharedHits acceptedQueries)

            use cancelled = new CancellationTokenSource()
            cancelled.Cancel()

            let session, cancelledQueries, cancelledOutcome, cancelledEvaluation =
                request (int size) cancelled.Token

            Assert.True(Result.isError cancelledEvaluation)
            Assert.True(cancelledOutcome.IsNone)
            Assert.Equal(0, ImportAdmission.count session)
            Assert.Equal(0L, ImportAdmissionFixture.sharedHits cancelledQueries))

    [<Fact; Trait("Category", "Projection")>]
    member _.``process admissions separate every trust input and never share admission rejections``() =
        ProjectionFixture.withBundle (fun _ path ->
            let cache = ImportAdmission.createCache 2 Int64.MaxValue

            let first = ImportAdmissionFixture.session cache

            let original =
                ImportAdmissionFixture.admit first (ImportAdmissionFixture.queries ()) path
                |> Helpers.get

            let _, otherTrust = ProjectionAuthority.createEphemeral ()

            for trust, package, cohort, diagnostic in
                [ otherTrust, ProjectionFixture.package, ProjectionFixture.cohort, "BKI404"
                  ProjectionFixture.verifier, ProjectionFixture.key "other", ProjectionFixture.cohort, "BKI402"
                  ProjectionFixture.verifier, ProjectionFixture.package, "other", "BKI403" ] do
                for _ in 1..2 do
                    let session = ImportAdmissionFixture.session cache
                    let queries = ImportAdmissionFixture.queries ()

                    let admit () =
                        ImportAdmission.admit session queries ImportAdmissionFixture.free trust package cohort path

                    let failure () =
                        match admit () with
                        | Error(InfrastructureFailure message) ->
                            Assert.Contains(diagnostic, message)
                            message
                        | other -> failwithf "changed admission input accepted: %A" other

                    Assert.Equal(failure (), failure ())
                    Assert.Equal(1L, ImportAdmissionFixture.misses queries)
                    Assert.Equal(1L, ImportAdmissionFixture.hits queries)
                    Assert.Equal(0L, ImportAdmissionFixture.sharedHits queries)
                    Assert.Equal(0, ImportAdmission.count session)

            let later =
                ImportAdmissionFixture.admit
                    (ImportAdmissionFixture.session cache)
                    (ImportAdmissionFixture.queries ())
                    path
                |> Helpers.get

            Assert.Same(Projection.admission original, Projection.admission later))

    [<Fact; Trait("Category", "Projection")>]
    member _.``changed dormant capsule bytes cannot borrow a retained process proof``() =
        ProjectionFixture.withBundle (fun _ path ->
            let cache = ImportAdmission.createCache 2 Int64.MaxValue

            let request () =
                let queries = ImportAdmissionFixture.queries ()

                let handle =
                    ImportAdmissionFixture.admit (ImportAdmissionFixture.session cache) queries path
                    |> Helpers.get

                handle, queries

            let originalBytes = File.ReadAllBytes path
            let first, _ = request ()
            let hash = ImportAdmissionFixture.capsule first

            let original =
                Projection.loadGeneric hash ProjectionFixture.cohort first |> Helpers.get

            let wireMemo = ImportAdmissionFixture.wireMemo ()

            let wire handle =
                ImportAdmissionFixture.wire
                    ImportAdmissionFixture.demand
                    (Some wireMemo)
                    [ [ ProjectionFixture.map ], ImportAdmissionFixture.dependency (Helpers.semanticContext ()) handle ]

            let expectedWire =
                wire first |> fst |> Helpers.get |> ImportAdmissionFixture.wireFacts

            let hostile =
                { ProjectionFixture.generic with
                    Definitions =
                        ProjectionFixture.generic.Definitions
                        |> List.map (fun definition ->
                            if definition.DefinitionKey = ProjectionFixture.privateMap then
                                { definition with Body = [] }
                            else
                                definition) }
                |> Projection.rehashGenericCapsule

            let input = ProjectionFixture.input ()

            let changedInput =
                { input with
                    Generics = [ hostile ]
                    Declarations =
                        input.Declarations
                        |> List.map (fun declaration ->
                            if declaration.GenericCapsule = Some hash then
                                { declaration with
                                    GenericCapsule = Some hostile.Hash }
                            else
                                declaration) }

            Projection.emit ProjectionFixture.trust path changedInput
            |> Helpers.get
            |> ignore

            let changed, changedQueries = request ()
            Assert.NotSame(Projection.admission first, Projection.admission changed)
            Assert.Equal(Projection.publicContract first, Projection.publicContract changed)
            Assert.Equal(1L, ImportAdmissionFixture.misses changedQueries)
            Assert.Equal(0L, ImportAdmissionFixture.sharedHits changedQueries)

            let repeated, repeatedQueries = request ()
            Assert.Same(Projection.admission changed, Projection.admission repeated)
            Assert.Equal(1L, ImportAdmissionFixture.sharedHits repeatedQueries)

            for handle in [ changed; repeated ] do
                let result, hits = wire handle
                Assert.Equal(0L, hits)

                match result with
                | Error(VerificationFailed message) -> Assert.Contains("empty-body", message)
                | other -> failwithf "hostile private image reused an earlier wire closure: %A" other

                match Projection.loadGeneric hostile.Hash ProjectionFixture.cohort handle with
                | Error(VerificationFailed message) ->
                    Assert.Contains("BKI229", message)
                    Assert.Contains("invalid executable definitions", message)
                    Assert.Contains("empty-body", message)
                | Error other -> failwithf "changed dormant capsule reported another failure: %A" other
                | Ok _ -> failwith "changed dormant capsule borrowed old proof"

                Assert.Contains($"generics/{ContentHash.value hostile.Hash}", Projection.loadedSections handle)

            Assert.Equal<string list>(Projection.loadedSections changed, Projection.loadedSections repeated)

            File.WriteAllBytes(path, originalBytes)
            let restored, restoredQueries = request ()
            Assert.Same(Projection.admission first, Projection.admission restored)
            Assert.Equal(1L, ImportAdmissionFixture.sharedHits restoredQueries)

            let restoredWire, wireHits = wire restored
            Assert.Equal(1L, wireHits)
            Assert.Equal(expectedWire, restoredWire |> Helpers.get |> ImportAdmissionFixture.wireFacts)

            let capsule =
                Projection.loadGeneric hash ProjectionFixture.cohort restored |> Helpers.get

            Assert.Same(Projection.capsuleFacts original, Projection.capsuleFacts capsule))

    [<Fact; Trait("Category", "Projection")>]
    member _.``process admission LRU bounds entries and total bytes without invalidating live consumers``() =
        ProjectionFixture.withBundle (fun root path ->
            let variant name marker =
                let variantPath = Path.Combine(root, name + ".bki")
                let input = ProjectionFixture.input ()

                let native =
                    Projection.nativeCompanion [ ProjectionFixture.key $"model.runtime.{marker}" ]

                Projection.emit
                    ProjectionFixture.trust
                    variantPath
                    { input with
                        Tooling = None
                        Native = Some native }
                |> Helpers.get
                |> ignore

                variantPath

            let second = variant "second" 1uy
            let third = variant "third" 2uy
            let size path = FileInfo(path).Length

            let request cache path =
                let queries = ImportAdmissionFixture.queries ()

                let handle =
                    ImportAdmissionFixture.admit (ImportAdmissionFixture.session cache) queries path
                    |> Helpers.get

                handle, queries

            for cache in
                [ ImportAdmission.createCache 0 Int64.MaxValue
                  ImportAdmission.createCache 1 0L
                  ImportAdmission.createCache 1 (size path - 1L) ] do
                let first, _ = request cache path
                let next, queries = request cache path
                Assert.NotSame(Projection.admission first, Projection.admission next)
                Assert.Equal(1L, ImportAdmissionFixture.misses queries)

            let exact = ImportAdmission.createCache 1 (size path)
            let first, _ = request exact path
            let next, _ = request exact path
            Assert.Same(Projection.admission first, Projection.admission next)

            let entries = ImportAdmission.createCache 2 Int64.MaxValue
            let first, _ = request entries path
            let secondHandle, _ = request entries second
            let touched, _ = request entries path
            Assert.Same(Projection.admission first, Projection.admission touched)
            request entries third |> ignore
            let stillFirst, _ = request entries path
            Assert.Same(Projection.admission first, Projection.admission stillFirst)
            let evictedSecond, _ = request entries second
            Assert.NotSame(Projection.admission secondHandle, Projection.admission evictedSecond)

            let bytes = ImportAdmission.createCache 3 (size second + size third)
            let secondHandle, _ = request bytes second
            let thirdHandle, _ = request bytes third
            let stillSecond, _ = request bytes second
            Assert.Same(Projection.admission secondHandle, Projection.admission stillSecond)

            let below = ImportAdmission.createCache 3 (size second + size third - 1L)
            let evictedSecond, _ = request below second
            let retainedThird, _ = request below third
            let stillThird, _ = request below third
            Assert.Same(Projection.admission retainedThird, Projection.admission stillThird)
            let newSecond, _ = request below second
            Assert.NotSame(Projection.admission evictedSecond, Projection.admission newSecond)
            let stillThird, _ = request bytes third
            Assert.Same(Projection.admission thirdHandle, Projection.admission stillThird)

            // An oversized image is served normally and does not evict a useful smaller image.
            let smaller = ImportAdmission.createCache 2 (size second)
            let retained, _ = request smaller second
            Assert.True(size path > size second)
            request smaller path |> ignore
            let retainedAgain, _ = request smaller second
            Assert.Same(Projection.admission retained, Projection.admission retainedAgain)

            let hash = ImportAdmissionFixture.capsule first

            Projection.loadGeneric hash ProjectionFixture.cohort first
            |> Helpers.get
            |> ignore

            Projection.loadGeneric hash ProjectionFixture.cohort secondHandle
            |> Helpers.get
            |> ignore)

    [<Fact; Trait("Category", "Projection")>]
    member _.``concurrent fresh requests publish one shared admission with isolated observations``() =
        ProjectionFixture.withBundle (fun _ path ->
            let cache = ImportAdmission.createCache 2 Int64.MaxValue
            use start = new Barrier(8)

            let consumers =
                [| for _ in 1..8 ->
                       Task.Run(fun () ->
                           let queries = ImportAdmissionFixture.queries ()
                           let session = ImportAdmissionFixture.session cache
                           start.SignalAndWait()
                           let handle = ImportAdmissionFixture.admit session queries path |> Helpers.get

                           let capsule =
                               Projection.loadGeneric
                                   (ImportAdmissionFixture.capsule handle)
                                   ProjectionFixture.cohort
                                   handle
                               |> Helpers.get

                           handle, capsule) |]
                |> Task.WhenAll
                |> _.Result

            let first, capsule = consumers[0]
            let before = Projection.loadedSections first

            Projection.loadTooling ProjectionFixture.tooling.Hash first
            |> Helpers.get
            |> ignore

            for index in 1..7 do
                let handle, laterCapsule = consumers[index]
                Assert.NotSame(first, handle)
                Assert.Same(Projection.admission first, Projection.admission handle)
                Assert.Same(Projection.capsuleFacts capsule, Projection.capsuleFacts laterCapsule)
                Assert.Equal<string list>(before, Projection.loadedSections handle))

    [<Fact; Trait("Category", "Projection")>]
    member _.``a refused warm charge does not refresh process admission recency``() =
        ProjectionFixture.withBundle (fun root path ->
            let cache = ImportAdmission.createCache 2 Int64.MaxValue

            let request path =
                ImportAdmissionFixture.admit
                    (ImportAdmissionFixture.session cache)
                    (ImportAdmissionFixture.queries ())
                    path
                |> Helpers.get

            let variant name =
                let path = Path.Combine(root, name + ".bki")
                let input = ProjectionFixture.input ()
                let native = Projection.nativeCompanion [ ProjectionFixture.key name ]

                Projection.emit ProjectionFixture.trust path { input with Native = Some native }
                |> Helpers.get
                |> ignore

                path

            let secondPath = variant "second"
            let thirdPath = variant "third"
            let first = request path
            let second = request secondPath
            let refusedSession = ImportAdmissionFixture.session cache

            let capacity =
                { Key = "imports"
                  Limit = "imported-bytes"
                  Maximum = 0
                  Observed = FileInfo(path).Length }

            let refuse _ _ = Error(CompilationCapacity capacity)

            match
                ImportAdmission.admit
                    refusedSession
                    (ImportAdmissionFixture.queries ())
                    refuse
                    ProjectionFixture.verifier
                    ProjectionFixture.package
                    ProjectionFixture.cohort
                    path
            with
            | Error(CompilationCapacity actual) -> Assert.Equal(capacity, actual)
            | other -> failwithf "refused warm hit was accepted: %A" other

            request thirdPath |> ignore
            Assert.Same(Projection.admission second, Projection.admission (request secondPath))
            Assert.NotSame(Projection.admission first, Projection.admission (request path)))

    [<Fact; Trait("Category", "Projection"); Trait("Category", "Query")>]
    member _.``cold and shared admissions record the same ordered distinct work and second image crossing``() =
        ProjectionFixture.withBundle (fun root path ->
            let otherPath = Path.Combine(root, "other.bki")
            let input = ProjectionFixture.input ()

            Projection.emit ProjectionFixture.trust otherPath { input with Tooling = None }
            |> Helpers.get
            |> ignore

            let cache = ImportAdmission.createCache 2 Int64.MaxValue
            let wireMemo = ImportAdmissionFixture.wireMemo ()

            for path in [ path; otherPath ] do
                ImportAdmissionFixture.admit
                    (ImportAdmissionFixture.session cache)
                    (ImportAdmissionFixture.queries ())
                    path
                |> Helpers.get
                |> ignore

            let total = 7L + FileInfo(path).Length + FileInfo(otherPath).Length

            let request shared maximum =
                let session =
                    if shared then
                        ImportAdmissionFixture.session cache
                    else
                        ImportAdmission.create ()

                let queries = ImportAdmissionFixture.queries ()
                let mutable receipt: WorkCharge list = []
                let mutable outcomes: Result<unit, CompilerFailure> list = []

                let charge identity bytes =
                    queries.ChargeDistinctWork("imported-bytes", maximum, identity, bytes)
                    |> CompilerFailure.ofQueryResult

                let evaluation =
                    queries.Evaluate(
                        QueryKey.create<int> "ordered-imports",
                        CancellationToken.None,
                        (fun () ->
                            queries.ChargeWork("imported-bytes", maximum, 7L) |> Helpers.get

                            let values, trace =
                                queries.CaptureWork(fun () ->
                                    [ path; path; otherPath ]
                                    |> List.map (fun path ->
                                        ImportAdmission.admit
                                            session
                                            queries
                                            charge
                                            ProjectionFixture.verifier
                                            ProjectionFixture.package
                                            ProjectionFixture.cohort
                                            path
                                        |> Result.bind (fun handle ->
                                            let dependency =
                                                ImportAdmissionFixture.dependency
                                                    (Helpers.semanticContext ())
                                                    handle

                                            SourceFreeDependencies.prepareWireCompilation
                                                (if shared then Some wireMemo else None)
                                                SourceFreeDependencies.computedSelectionIndexes
                                                queries
                                                ImportAdmissionFixture.demand
                                                [ [ ProjectionFixture.map; ProjectionFixture.cell ], dependency ]
                                            |> Result.map ignore
                                            |> Result.mapError (
                                                DependencyFailure >> CompilationHost.sourceFreeFailure
                                            ))))

                            outcomes <- values
                            receipt <- trace
                            Ok 0),
                        ContentHash.ofString << string
                    )

                outcomes, receipt, evaluation, queries.Statistics().RequestWork

            for maximum in [ int total; int total - 1 ] do
                let cold, coldReceipt, coldEvaluation, coldWork = request false maximum
                let shared, sharedReceipt, sharedEvaluation, sharedWork = request true maximum
                Assert.Equal<Result<unit, CompilerFailure> list>(cold, shared)
                Assert.Equal<WorkCharge list>(coldReceipt, sharedReceipt)
                Assert.Equal(coldEvaluation, sharedEvaluation)
                Assert.Equal<Map<string, int64>>(coldWork, sharedWork)
                Assert.Equal(Some total, sharedWork |> Map.tryFind "imported-bytes")
                Assert.Equal(3, sharedReceipt.Length)
                Assert.Equal(sharedReceipt[0].Distinct, sharedReceipt[1].Distinct)
                Assert.NotEqual(sharedReceipt[0].Distinct, sharedReceipt[2].Distinct)
                Assert.Equal(Ok(), shared[0])
                Assert.Equal(Ok(), shared[1])

                if maximum = int total then
                    Assert.Equal(Ok(), shared[2])
                else
                    match shared[2] with
                    | Error(CompilationCapacity capacity) ->
                        Assert.Equal("imported-bytes", capacity.Limit)
                        Assert.Equal(total, capacity.Observed)
                        Assert.Equal(maximum, capacity.Maximum)
                    | other -> failwithf "second exact image did not cross current capacity: %A" other)

    [<Fact; Trait("Category", "Projection")>]
    member _.``interface vectors bind dormant actual bytes without demanding them``() =
        ProjectionFixture.withBundle (fun _ path ->
            let admit () =
                Projection.readImage path
                |> Result.bind (fun image ->
                    Projection.admissionInputs
                        ProjectionFixture.verifier
                        ProjectionFixture.package
                        ProjectionFixture.cohort
                        image
                    |> Projection.admit)
                |> Helpers.get
                |> Projection.consume

            let original = admit ()
            let observed = Projection.loadedSections original
            let vector = Projection.interfaceVector original
            Assert.Equal<string list>(observed, Projection.loadedSections original)
            let name = $"tooling/{ContentHash.value ProjectionFixture.tooling.Hash}"

            let oldHash, newHash =
                ProjectionFixture.rewriteSection path name (fun bytes ->
                    bytes[0] <- bytes[0] ^^^ 1uy
                    bytes)

            // Keep the authenticated expected hash unchanged: only the dormant actual
            // payload differs. Admission still succeeds until that section is demanded.
            File.ReadAllBytes path
            |> ProjectionFixture.replaceAscii newHash oldHash
            |> fun bytes -> File.WriteAllBytes(path, bytes)

            let changed = admit ()
            Assert.Equal(Projection.publicContract original, Projection.publicContract changed)
            let changedVector = Projection.interfaceVector changed

            // Only the channels holding the tooling section move; the bytes the archive
            // directory still vouches for are bound by their actual content.
            Assert.NotEqual(vector.Implementation, changedVector.Implementation)
            Assert.NotEqual(vector.Tooling, changedVector.Tooling)
            Assert.Equal(vector.PublicContract, changedVector.PublicContract)
            Assert.Equal(vector.Companion, changedVector.Companion)
            Assert.Equal(vector.Codegen, changedVector.Codegen)
            Assert.Equal(vector, Projection.interfaceVector original)

            // The image route over the same bytes computes the same vector.
            Assert.Equal(
                changedVector,
                Projection.readImage path
                |> Result.bind Projection.imageInterfaceVector
                |> Helpers.get
            )

            Assert.Equal<string list>(observed, Projection.loadedSections changed)

            match Projection.loadTooling ProjectionFixture.tooling.Hash changed with
            | Error(HashMismatch _) -> ()
            | other -> failwithf "dormant payload lost its ordinary hash rejection: %A" other)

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

            let prepare () =
                let index = ProjectionTypeIndex.projectedTypeIndex declarations applications arrays

                ProjectionTypeIndex.projectedDispositionCopyIndexed
                    index.Declarations
                    index.Applications
                    index.Arrays
                    CopyBounds.concrete

            let staged = prepare ()

            for root in roots @ List.rev roots do
                Assert.Equal(prepare () root, staged root))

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
        let linker = CompilationHost.findLinker (BuildRequest.ofProcess ()) |> Option.get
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
                          CompilationHost.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults

                      let _, _, compile, _ =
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
                { CompilationHost.compilationWorkMeasured (BuildRequest.ofProcess ()) QueryLimits.defaults true with
                    BoundAggregateWork = aggregate }

            let output = Path.Combine(root, "replay", Guid.NewGuid().ToString("N"))
            Directory.CreateDirectory output |> ignore
            let _, _, compile, _ = PackageCompilation.libraryCompiler memo work snapshot output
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
            CompilationHost.findLinker (BuildRequest.ofProcess ())
            |> Option.get
            |> CompilationHost.toolchainIdentity

        let memo = LibraryCompilationMemo.create 8

        let work =
            { CompilationHost.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults with
                BoundAggregateWork = true }

        let compileTrusted work manifest output =
            let app = Loader.load manifest target "release" toolchain |> Helpers.get
            let library = app.Dependencies |> List.exactlyOne |> snd
            let staging = Path.Combine(root, output)
            Directory.CreateDirectory staging |> ignore
            let _, _, compile, _ = PackageCompilation.libraryCompiler memo work app staging
            compile library

        compileTrusted work granted "granted-out" |> Helpers.get |> ignore
        let admitted = ImportAdmission.count work.Imports
        Assert.True(admitted > 0)

        // The ungranted root shares the session's admissions and memo but not the grant.
        match compileTrusted work ungranted "ungranted-out" with
        | Error(PackageDiagnostics([ source ], [ diagnostic ])) ->
            Assert.Equal(librarySource, source.SourceFile)
            Assert.Equal("PRJ032", diagnostic.Id)
        | result -> failwithf "expected PRJ032 for the ungranted root, got %A" result

        // The failed compilation retained nothing in the session.
        Assert.Equal(admitted, ImportAdmission.count work.Imports)

        let fresh =
            CompilationHost.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults

        match compileTrusted fresh ungranted "ungranted-fresh-out" with
        | Error(PackageDiagnostics([ source ], [ diagnostic ])) ->
            Assert.Equal(librarySource, source.SourceFile)
            Assert.Equal("PRJ032", diagnostic.Id)
        | result -> failwithf "shared process memo lent a root's authority to fresh work: %A" result

        Assert.Equal(0, ImportAdmission.count fresh.Imports)
