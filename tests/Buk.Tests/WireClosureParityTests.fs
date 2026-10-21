// What this file is:
// PERF-VERIFY-001 T3.13 parity evidence for the source-free wire closure. `WireClosureParityTests`
// and `WireClosureHostileTests` are xUnit classes.
// What it does:
// For a pinned corpus sample (every 160th single-file case and three check cases), prepares the
// root's imports and builds it, and compares the complete closure selection (each contract's key,
// name, kind, capsule and relations in order; type applications, fixed arrays, conformances,
// relations, capsules and their authorities; the public contract) and the build's published files
// or rendered diagnostics with tests/fixtures/perf-parity/t3-13.json, captured at the task's parent.
// The hostile class pins the branches no corpus closure reaches: the symbolic-ownership conflict
// (BKI217) of bundle and capsule-private declarations, the capsule owner of a member-binding
// target, and first-wins on duplicate declaration keys.
// Why and how:
// The closure verifies its conformances against one verification context per selection and reads
// the bundle-invariant identity facts from the per-admission selection index; neither may change a
// selected declaration, its order, a rejection or a diagnostic. BUK_PARITY_CAPTURE=<directory>
// writes one JSON per case there instead of comparing; that is how the golden is produced.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

module internal WireClosureParity =
    let private sha256 (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    let repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    /// The memo of the parity rows: Std compiles once, later rows reuse it.
    let memo =
        lazy (LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity)

    let private contract (declaration: DeclarationContract) =
        String.concat
            "|"
            [ StableKey.value declaration.DeclarationKey
              declaration.Name
              (match declaration.Shape with
               | ConstantDeclaration _ -> "constant"
               | TypeDeclaration _ -> "type"
               | TypeAliasDeclaration _ -> "alias"
               | FunctionDeclaration _ -> "function"
               | InterfaceDeclaration _ -> "interface")
              declaration.GenericCapsule
              |> Option.map ContentHash.value
              |> Option.defaultValue "-"
              String.concat "," (declaration.Relations |> List.map ContentHash.value) ]

    /// The root's complete closure selection, in preparation order, or its preparation failure.
    let selection case manifest =
        let value =
            PackageCompilation.createSessionWithPolicyMeasured
                (BuildRequest.ofProcess ())
                QueryLimits.defaults
                manifest
                true
            |> Result.bind (fun (session: CompilerSession, _) ->
                PackageCompilation.consumerImports
                    memo.Value
                    (BuildRequest.ofProcess ())
                    QueryLimits.defaults
                    (QueryExecutor(QueryLimits.defaults, measure = false))
                    session.Snapshot
                    (FfiBindgen.captureAuthorities (BuildRequest.ofProcess ()) QueryLimits.defaults session.Snapshot))
            |> function
                | Ok(_, prepared) ->
                    let compilation = prepared.Compilation

                    String.concat
                        "\n--\n"
                        [ String.concat "\n" (compilation.Contracts |> List.map contract)
                          String.concat "\n" (compilation.TypeApplications |> List.map (_.TypeKey >> StableKey.value))
                          String.concat "\n" (compilation.FixedArrays |> List.map (_.TypeKey >> StableKey.value))
                          String.concat
                              "\n"
                              (compilation.Conformances |> List.map (_.ConformanceKey >> StableKey.value))
                          String.concat "\n" (compilation.Relations |> List.map (_.Hash >> ContentHash.value))
                          String.concat "\n" (compilation.Generics |> List.map (_.Hash >> ContentHash.value))
                          String.concat
                              "\n"
                              (compilation.GenericAuthorities
                               |> List.map (Projection.capsuleFacts >> _.Hash >> ContentHash.value))
                          ContentHash.value compilation.PublicContract ]
                | Error failure -> $"failure %A{failure}"

        let hash = sha256 value
        // BUK_PARITY_RENDER (BP-R258/BP-R259f): the joined closure text this row hashes.
        ParityRender.write "t3-13" $"{case}/closure" hash value
        [| $"{case}/closure", hash |]

    /// Compares one case's hashes with the T3.13 golden, or writes them under BUK_PARITY_CAPTURE.
    let check case (actual: (string * string) array) =
        let actual =
            actual
            |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected =
                NativeOutputParity.golden (repository ()) "t3-13"
                |> Seq.filter (fun entry -> entry.Key.StartsWith(case + "/", StringComparison.Ordinal))
                |> Seq.map (fun entry -> entry.Key, entry.Value)
                |> Seq.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))
                |> Seq.toArray

            Assert.NotEmpty expected
            Assert.Equal<(string * string) array>(expected, actual)
        | directory ->
            Directory.CreateDirectory directory |> ignore
            let values = Dictionary<string, string>(StringComparer.Ordinal)

            for key, value in actual do
                values[key] <- value

            File.WriteAllText(
                Path.Combine(directory, case.Replace('/', '_') + ".json"),
                JsonSerializer.Serialize(values, JsonSerializerOptions(WriteIndented = true))
            )

[<Trait("Slice", "projection")>]
[<Trait("Category", "WireClosure")>]
type WireClosureParityTests() =

    static member CorpusSample: obj array seq =
        [ "check/generic-requires.buk"
          "check/memory-safety/interface-result-shared-source.buk"
          "check/modules-alias-beside-conformed-type"
          "fail/borrow-aliases/holder-write-live-closure.buk"
          "fail/borrow-fix-g4a/mustdrop-transitive-owner-field-transfer-custom-cleanup.buk"
          "fail/borrow-fix-g6a/shared-get-use-owner-escapes.buk"
          "fail/box-parameter/use-after-take.buk"
          "fail/diagnostics/use-bound-place-reset-while-borrowed.buk"
          "fail/let-patterns/tuple-byte-literal.buk"
          "fail/memory-safety/call-access-by-value-receiver.buk"
          "fail/memory-safety/g10-rr04b-list-add-take-live-span.buk"
          "fail/memory-safety/g1a-scope-child-body-view-body-write-no-later-use.buk"
          "fail/memory-safety/g3b4-md-replace-nested-mustdrop.buk"
          "fail/memory-safety/g4b2b3-arg-other-result-type-kept.buk"
          "fail/memory-safety/g9b-esc-nested-span-return-direct.buk"
          "fail/memory-safety/shared-downgrade-let-holder-take-token.buk"
          "fail/memory-safety/write-token-forward-associated-type.buk"
          "fail/relations/change-parameter-stored-once-keeps-entry.buk"
          "fail/std-kernel/memory-root-does-not-reexport-text.buk"
          "run/borrow-fix-g10r2/generic-body-ownedarray.buk"
          "run/borrow-fix-g4b2b2b/g4b2b2b-list-full-addreserved-after-next-panics.buk"
          "run/borrow-fix-g6c/call-result-reads-owner-in-if.buk"
          "run/box-take/aggregate-tuple-valid.buk"
          "run/edge-reclaim/catch-moved-aggregate.buk"
          "run/interpolation/public-radix-128-panics.buk"
          "run/memory-safety/callable-borrow-contract-take-argument.buk"
          "run/memory-safety/g11b/other-root-check-control.buk"
          "run/memory-safety/g3b2-u06-is-option-temp-binding.buk"
          "run/memory-safety/g4b2d-guard-loop-backedge-definite-kill-valid.buk"
          "run/memory-safety/shared-downgrade-generic-var-holder-token.buk"
          "run/recursive-storage/bounded-template-explicit-disposal.buk"
          "run/relations/nested-element-store-retention.buk"
          "run/views/look-receiver-view-into-move-only-self.buk" ]
        |> Seq.map (fun case -> [| box case |])

    [<Theory; MemberData(nameof WireClosureParityTests.CorpusSample); Trait("Category", "Native")>]
    member _.``T3.13 corpus sample closure selections and outputs equal the parent golden``(path: string) =
        let casePath = Path.Combine(Corpus.directory (), path)
        let header = Corpus.headerFile casePath

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes header) |> Helpers.get

        let case = Corpus.parse (Text.content source) |> Helpers.get
        let key = "corpus/" + path

        Helpers.withArtifactRoot "wire-closure-parity" (fun root ->
            let manifest = Corpus.writePackage root casePath case

            Array.append
                (WireClosureParity.selection key manifest)
                (ImportFactsParity.build WireClosureParity.memo.Value key root manifest (Path.Combine(root, "out")))
            |> WireClosureParity.check key)

module internal WireClosureHostile =
    let private fixtureDeclaration key =
        ProjectionFixture.input().Declarations
        |> List.find (_.DeclarationKey >> (=) key)

    /// A struct like the fixture's `Cell` at `model/core/type/<leaf>`, named `name`, whose generic
    /// parameters are `parameters`:
    /// keys without a parameter step, so each claims the declaration as its symbolic owner.
    let genericType leaf name (parameters: StableKey list) =
        let cell = fixtureDeclaration ProjectionFixture.cell

        match cell.Shape with
        | TypeDeclaration type' ->
            { cell with
                DeclarationKey = ProjectionFixture.key ("model/core/type/" + leaf)
                Name = name
                Shape =
                    TypeDeclaration
                        { type' with
                            GenericParameters = parameters |> List.mapi (fun index key -> $"T{index}", key) } }
        | _ -> failwith "expected the fixture's struct"

    /// `input` with its public types laid out on the host target like the fixture's `Cell`.
    let laidOut (input: ProjectionInput) =
        let host = Buk.Project.Target.admittedHost () |> Helpers.get

        let layouts =
            input.Declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration _ -> Some(declaration.DeclarationKey, { Size = 4; Alignment = 4 })
                | _ -> None)

        { input with
            Targets = [ Projection.targetOverlay host.Triple 64 layouts ] }

    /// A copy of the fixture's capsule-bearing `Map` under `key`.
    let capsuleBearing key =
        { fixtureDeclaration ProjectionFixture.map with
            DeclarationKey = ProjectionFixture.key key }

    /// Emits `input`, admits it and selects `required` through the source-free closure.
    let closure name input required =
        Helpers.withArtifactRoot ("wire-closure-hostile-" + name) (fun root ->
            let path = Path.Combine(root, name + ".bki")

            Projection.emit ProjectionFixture.trust path (laidOut input)
            |> ProjectionFixture.get
            |> ignore

            Service.loadSourceFreeDependency
                ProjectionFixture.verifier
                ProjectionFixture.package
                ProjectionFixture.cohort
                path
            |> Result.bind (Service.compileSourceFree required))

    // Two claimed keys whose ordinal order is the reverse of their claim order, so a report by
    // key order or by the last claim names `alpha`; the first claim names `zeta`.
    let zeta = ProjectionFixture.key "model/core/zeta"
    let alpha = ProjectionFixture.key "model/core/alpha"

    let rejectsWith (expected: string) outcome =
        match outcome with
        | Error(VerificationFailed message) -> Assert.Equal(expected, message)
        | other -> failwithf "expected %s, got %A" expected other

    let ownershipConflict (key: StableKey) (owners: string list) =
        $"BKI217 declarations disagree on symbolic type ownership for '{StableKey.value key}': {owners}"

// PERF-VERIFY-001 T3.13 early review F1: the closure's delta conflict check and its first-wins
// merges reach branches no corpus closure reaches; these hostile bundles pin each of them.
[<Trait("Slice", "projection")>]
[<Trait("Category", "WireClosure")>]
type WireClosureHostileTests() =

    [<Fact; Trait("Category", "Projection")>]
    member _.``bundle declarations that disagree on symbolic ownership report the first claimed key``() =
        let input = ProjectionFixture.input ()

        let input =
            { input with
                Declarations =
                    input.Declarations
                    @ [ WireClosureHostile.genericType
                            "pair.a"
                            "PairA"
                            [ WireClosureHostile.zeta; WireClosureHostile.alpha ]
                        WireClosureHostile.genericType
                            "pair.b"
                            "PairB"
                            [ WireClosureHostile.alpha; WireClosureHostile.zeta ] ] }

        WireClosureHostile.closure "bundle-symbolic-conflict" input [ ProjectionFixture.cell ]
        |> WireClosureHostile.rejectsWith (
            WireClosureHostile.ownershipConflict
                WireClosureHostile.zeta
                [ "model/core/type/pair.a"; "model/core/type/pair.b" ]
        )

    [<Fact; Trait("Category", "Projection")>]
    member _.``a capsule private declaration that disagrees on symbolic ownership reports the first claimed key``() =
        let input = ProjectionFixture.input ()

        let counterfeit =
            WireClosureHostile.genericType
                "private.pair"
                "PrivatePair"
                [ WireClosureHostile.alpha; WireClosureHostile.zeta ]

        let capsule =
            { ProjectionFixture.generic with
                PrivateDeclarations = [ counterfeit ]
                PrivateClosure = ProjectionFixture.generic.PrivateClosure @ [ counterfeit.DeclarationKey ] }
            |> Projection.rehashGenericCapsule

        let input =
            { input with
                Declarations =
                    (input.Declarations
                     |> List.map (fun declaration ->
                         if declaration.GenericCapsule = Some ProjectionFixture.generic.Hash then
                             { declaration with
                                 GenericCapsule = Some capsule.Hash }
                         else
                             declaration))
                    @ [ WireClosureHostile.genericType
                            "pair.a"
                            "PairA"
                            [ WireClosureHostile.zeta; WireClosureHostile.alpha ] ]
                Generics = [ capsule ] }

        // A selection without the capsule agrees: only the private declaration disagrees.
        WireClosureHostile.closure "private-symbolic-agree" input [ ProjectionFixture.cell ]
        |> Helpers.get
        |> ignore

        WireClosureHostile.closure "private-symbolic-conflict" input [ ProjectionFixture.map ]
        |> WireClosureHostile.rejectsWith (
            WireClosureHostile.ownershipConflict
                WireClosureHostile.zeta
                [ "model/core/type/pair.a"; "model/core/type/private.pair" ]
        )

    [<Fact; Trait("Category", "Projection")>]
    member _.``a member-binding target prefixed by two capsule keys belongs to the first in bundle order``() =
        let outer = WireClosureHostile.capsuleBearing "model/core/function/map"

        let inner =
            WireClosureHostile.capsuleBearing "model/core/function/map/application/inner"

        let target = "model/core/function/map/application/inner/application/leaf"

        let owner declarations =
            SourceFreeDependencies.capsuleApplicationOwner
                (SourceFreeDependencies.capsuleDeclarations declarations)
                target

        Assert.Equal(Some outer.DeclarationKey, owner [ outer; inner ])
        Assert.Equal(Some inner.DeclarationKey, owner [ inner; outer ])
        // A declaration without a capsule owns no application.
        Assert.Equal(Some inner.DeclarationKey, owner [ { outer with GenericCapsule = None }; inner ])
        Assert.Equal(None, owner [ { outer with GenericCapsule = None } ])
        // A key that ends inside a step owns nothing.
        Assert.Equal(None, owner [ WireClosureHostile.capsuleBearing "model/core/function/ma" ])

    [<Fact; Trait("Category", "Projection")>]
    member _.``duplicate declaration keys resolve to the first declaration``() =
        let first = WireClosureHostile.capsuleBearing "model/core/function/map"

        let second =
            { first with
                Name = "Second"
                GenericCapsule = None }

        Assert.Equal(
            "Map",
            (SourceFreeDependencies.firstByKey [ first; second ]
             |> Map.find first.DeclarationKey)
                .Name
        )

        Assert.Equal(
            "Second",
            (SourceFreeDependencies.firstByKey [ second; first ]
             |> Map.find first.DeclarationKey)
                .Name
        )

        let twice = { first with Name = "Twice" }

        Assert.Equal(
            (0, first.DeclarationKey),
            (SourceFreeDependencies.capsuleDeclarations [ first; twice ])[StableKey.value first.DeclarationKey]
        )

        Assert.Equal(
            (1, first.DeclarationKey),
            (SourceFreeDependencies.capsuleDeclarations [ second; first; twice ])[StableKey.value first.DeclarationKey]
        )
