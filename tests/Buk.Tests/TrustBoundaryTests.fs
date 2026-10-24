// What this file is:
// The FN7 trust-boundary hardening of BP-R170 (BORROW-CLOSEOUT-001 CLOSEOUT-TRUST): the producer
// signature is the trust root, and these tests pin what a consumer still checks behind it.
// What it does:
// Re-signs genuine natively built libraries with the trusted producer signer through the FUZZ
// re-seal route (FuzzBki.reseal, resealNamed) and requires each forgery to be refused at import
// with its named code while the unmodified twin runs: a generic template's contract weaker than
// the facts its capsule re-derives (BKI253), structural Disjoint places outside the signature
// (row F3s), and a contract swapped onto another function (BKI302 under the original signature,
// BKI404 under any other signer). BKI253 compares result facts only (BP-R244); a dropped
// retention atom or FR1 failure fact fails closed in the consumer's verification of the capsule
// body, with the codes its cells pin.
// Why and how:
// A party holding the producer key can ship arbitrary native code, so a native-only body's
// contract is as trusted as that code (compiler/trusted-base.md, decision FN7). Where the bundle
// itself carries the evidence (a capsule's executable body, the signature's own shape), the
// consumer re-derives it instead of trusting the signer.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Semantics
open Buk.Compiler
open Buk.Project
open Xunit

// BP-R170 (FN7 hardening): the consumer cross-checks a generic template's published relation
// contract against the facts its shipped executable capsule re-derives. Every library is the
// genuine generic twin (FuzzBki.genericTwin, built natively); each forgery replaces Pick's
// relation section and is re-signed by the trusted producer signer through the FUZZ re-seal
// route, which renames the capsule that lists the relation and repoints the declaration.
[<Trait("Category", "TrustBoundary")>]
type CapsuleContractTrustTests() =
    static let signer () = CompilationHost.projectionSigner ()

    // The one published relation section of `declaration` in package `package`, and its descriptor.
    static let relationOf (package: string) (declaration: string) (bki: string) =
        let hash =
            Projection.readImage bki
            |> Result.bind (fun image ->
                Projection.admissionInputs
                    (CompilationHost.projectionTrust ())
                    (StableKey.create package |> Helpers.get)
                    CompilationHost.projectionCohort
                    image
                |> Projection.admit)
            |> Result.map Projection.consume
            |> Helpers.get
            |> Projection.declarations
            |> List.find (fun candidate -> candidate.Name = declaration)
            |> _.Relations
            |> List.exactlyOne

        let name = "relations/" + ContentHash.value hash

        let descriptor =
            FuzzBki.archiveSections (File.ReadAllBytes bki)
            |> List.find (fst >> (=) name)
            |> snd
            |> ProjectionCodec.decodeRelation
            |> Helpers.get

        name, descriptor

    static let pickRelation = relationOf "picks" "Pick"

    // `bki` with `relation` replaced by `atoms`, re-signed by the trusted signer, under `root`.
    static let resealed (root: string) (bki: string) name relation atoms =
        let bytes =
            RelationDescriptor.create atoms
            |> Helpers.get
            |> Projection.relationSummary
            |> ProjectionCodec.encodeRelation

        let image =
            FuzzBki.reseal (signer ()) (File.ReadAllBytes bki) relation bytes |> Helpers.get

        let directory = Path.Combine(root, "forged-" + name)
        Directory.CreateDirectory directory |> ignore
        let path = Path.Combine(directory, Path.GetFileName bki)
        File.WriteAllBytes(path, (image: byte array))
        path

    static let right (source: BoundaryPlace) = source.Root = ParameterRoot 1

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a re-signed capsule contract weaker than its body is refused while its twin runs``() =
        let twin = FuzzBki.genericTwin ()
        let relation, genuine = pickRelation twin.Bki
        let atoms = RelationDescriptor.relations genuine
        let result = { Root = ResultRoot; Path = [] }

        // The genuine contract lists both buffers as the result's exclusive and backing sources.
        Assert.Contains(
            atoms,
            fun atom ->
                match atom with
                | ExclusiveBorrow(target, sources) -> target = result && sources |> List.exists right
                | _ -> false
        )

        Assert.Contains(
            atoms,
            fun atom ->
                match atom with
                | BackedBy(target, sources) -> target = result && sources |> List.exists right
                | _ -> false
        )

        // The genuine twin: its consumer runs 42 source-free, its violation stays SEM202.
        let compiled = twin.Compile twin.Bki twin.Consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                twin.Artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(twin.Root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match twin.Compile twin.Bki twin.Violation with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | other -> failwithf "the genuine generic twin lost the right loan: %A" other

        let without kind =
            atoms
            |> List.map (fun atom ->
                match kind, atom with
                | "exclusive", ExclusiveBorrow(target, sources) ->
                    ExclusiveBorrow(target, sources |> List.filter (right >> not))
                | "backed", BackedBy(target, sources) -> BackedBy(target, sources |> List.filter (right >> not))
                | "both", ExclusiveBorrow(target, sources) ->
                    ExclusiveBorrow(target, sources |> List.filter (right >> not))
                | "both", BackedBy(target, sources) -> BackedBy(target, sources |> List.filter (right >> not))
                | _ -> atom)

        let problems = ResizeArray<string>()

        for kind in [ "exclusive"; "backed"; "both" ] do
            let path = resealed twin.Root twin.Bki ("weaker-" + kind) relation (without kind)

            for label, program in [ "consumer", twin.Consumer; "violation", twin.Violation ] do
                match twin.Compile path program with
                | Ok _ -> problems.Add $"weaker {kind}: the {label} was admitted"
                | Error failure ->
                    let text = sprintf "%A" failure

                    // The backing-only weakening keeps the exclusive fact over `right`, so its
                    // violation may be refused by that fact first (the consumer's own SEM202).
                    let refusedByKeptExclusive =
                        kind = "backed" && label = "violation" && text.Contains "SEM202"

                    if not (text.Contains "BKI253" || refusedByKeptExclusive) then
                        problems.Add $"weaker {kind}: the {label} was refused by another check: {text}"

        // A re-signed contract that is stronger than the body (an extra invalidation event) is no
        // weakening: it is admitted and the consumer runs.
        let stronger =
            resealed
                twin.Root
                twin.Bki
                "stronger"
                relation
                (atoms
                 @ [ InvalidatedBy(result, NextChange { Root = ParameterRoot 0; Path = [] }) ])

        match twin.Compile stronger twin.Consumer with
        | Ok compiled ->
            let executable =
                NativeSupport.linkPublishedConsumer
                    twin.Artifact
                    compiled.Artifact.Objects
                    []
                    (Path.Combine(twin.Root, "stronger-run"))

            Assert.Equal(42, Helpers.run executable)
        | Error failure -> problems.Add $"stronger: refused %A{failure}"

        Assert.True(problems.Count = 0, String.concat "\n" problems)

    // rev-final-s3 F1: BKI253 compares result facts only. A re-signed capsule contract that drops
    // a retention atom (Keep[T] stores its view into its Change slot) or an FR1 failure fact
    // (Fault[T] fails with a view of its input) still fails closed at the consumer, which lowers
    // the capsule and verifies the template's body against the published contract: retention by
    // the store check (BorrowForwarding.rejectUnretainedStore), a failure fact by the fail-exit
    // checks (BorrowExports.verifyStatedFailureExit, authenticateReturn). The consumer and the
    // violation are refused with the codes pinned here (every code in the refusal): for retention,
    // SEM351 is the escape the dropped fact leaves in the capsule body; for a failure fact, SEM358
    // is the fail exit outside the stated failure relation (BP-R245 2bd025cbb made the stated FR1
    // check report it); both are reported as the consumer's own
    // diagnostic, not as an invalid imported fact (owner decision 9); extending BKI253 to these
    // kinds is BORROW-CLOSEOUT-002 C10. Each genuine twin runs 42 source-free, natively and in a
    // poison-quarantine-v1 build, and its violation stays SEM202. The failure twin is also the
    // regression of BP-R244a: BKI253 refused it (CompilerInvariantFailure) while it compared
    // FR1 failure facts it cannot cover.
    [<Theory; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    [<InlineData("retention", "SEM351", "SEM351")>]
    [<InlineData("failure", "SEM358", "SEM202")>]
    member _.``a re-signed capsule contract that drops a non-result fact fails closed while its twin runs``
        (kind: string, consumer: string, violation: string)
        =
        let build, package, declaration, dropped =
            match kind with
            | "retention" -> FuzzBki.retentionTwinWith, "keeps", "Keep", RelationDescriptor.isRetention
            | _ ->
                FuzzBki.failureTwinWith,
                "faults",
                "Fault",
                (function
                | FailureRelation _ -> true
                | _ -> false)

        let twin = build None
        let relation, genuine = relationOf package declaration twin.Bki
        let atoms = RelationDescriptor.relations genuine
        Assert.Contains(atoms, (fun atom -> dropped atom))

        let compiled = twin.Compile twin.Bki twin.Consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                twin.Artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(twin.Root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        match twin.Compile twin.Bki twin.Violation with
        | Error(ConsumerDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | other -> failwithf "the genuine %s twin lost its loan: %A" kind other

        // The genuine twin in a poison-quarantine-v1 build (BP-R139): library and source-free
        // consumer built under the oracle, linked, run 42 with no oracle violation.
        let oracle = build (Some(NativeSupport.oracleRequest ()))
        let oracleCompiled = oracle.Compile oracle.Bki oracle.Consumer |> Helpers.get

        let oracleExecutable =
            NativeSupport.linkPublishedConsumer
                oracle.Artifact
                oracleCompiled.Artifact.Objects
                []
                (Path.Combine(oracle.Root, "source-free-oracle"))

        let start =
            Diagnostics.ProcessStartInfo(oracleExecutable, UseShellExecute = false, RedirectStandardError = true)

        use child = Diagnostics.Process.Start start
        let stderr = child.StandardError.ReadToEnd()
        child.WaitForExit()
        Assert.Equal(42, child.ExitCode)
        Assert.False(NativeSupport.hasRuntimeOracleViolation stderr, stderr)

        let path =
            resealed twin.Root twin.Bki ("dropped-" + kind) relation (atoms |> List.filter (dropped >> not))

        let codes =
            [ for label, program in [ "consumer", twin.Consumer; "violation", twin.Violation ] ->
                  match twin.Compile path program with
                  | Ok _ -> $"{label}: admitted"
                  | Error failure ->
                      let found =
                          RegularExpressions.Regex.Matches(sprintf "%A" failure, @"\b[A-Z]{3}[0-9]{3}\b")
                          |> Seq.map _.Value
                          |> Seq.distinct
                          |> Seq.sort

                      $"{label}: " + String.Join(",", found) ]

        Assert.Equal<string list>([ $"consumer: {consumer}"; $"violation: {violation}" ], codes)

    // BP-R170 item 2: a function's relation contract is bound to that function by the signed
    // manifest (each declaration names its relation sections by content hash; the manifest signs
    // every section hash), and a library's `.bki` is bound to its object set by the producer that
    // emits both (a stored pair is authenticated as one unit: LibraryArtifactCacheTests
    // "an interface or object from another validly signed entry never pairs with this one").
    // Swapping two functions' contracts therefore needs the producer key: under the original
    // signature it is BKI302, and re-signed by any other signer it is BKI404.
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a relation contract swapped onto another function is refused under one signature``() =
        let twin = FuzzBki.genuineTwin ()

        let declarations =
            Projection.readImage twin.Bki
            |> Result.bind (fun image ->
                Projection.admissionInputs
                    (CompilationHost.projectionTrust ())
                    (StableKey.create "picks" |> Helpers.get)
                    CompilationHost.projectionCohort
                    image
                |> Projection.admit)
            |> Result.map Projection.consume
            |> Helpers.get
            |> Projection.declarations

        let contractOf name =
            declarations
            |> List.find (fun declaration -> declaration.Name = name)
            |> _.Relations
            |> List.exactlyOne
            |> ContentHash.value

        let pick, pickView = contractOf "Pick", contractOf "PickView"
        Assert.NotEqual<string>(pick, pickView)

        // Pick's contract (exclusive over both buffers) and PickView's (shared) trade places.
        let swap (bytes: byte array) =
            let placeholder = System.String('x', pick.Length)

            bytes
            |> ProjectionFixture.replaceAscii pick placeholder
            |> ProjectionFixture.replaceAscii pickView pick
            |> ProjectionFixture.replaceAscii placeholder pickView

        let directory = Path.Combine(twin.Root, "swapped")
        Directory.CreateDirectory directory |> ignore

        let refusedWith (label: string) (expected: string) (path: string) =
            match twin.Compile path twin.Consumer with
            | Ok _ -> failwith $"{label}: a swapped contract was admitted"
            | Error failure -> Assert.True((sprintf "%A" failure).Contains expected, $"{label}: %A{failure}")

        // Under the original signature: the declarations section no longer matches it.
        let unsigned = Path.Combine(directory, "unsigned.bki")
        File.Copy(twin.Bki, unsigned)
        ProjectionFixture.rewriteSection unsigned "declarations" swap |> ignore
        refusedWith "original signature" "BKI302 manifest/directory references differ" unsigned

        // Re-sealed consistently by a signer the consumer does not trust.
        let attacker, _ = ProjectionAuthority.createEphemeral ()
        let foreign = Path.Combine(directory, "foreign.bki")

        FuzzBki.resealNamed attacker (File.ReadAllBytes twin.Bki) "declarations" swap
        |> Helpers.get
        |> fun (image: byte array) -> File.WriteAllBytes(foreign, image)

        refusedWith "attacker signer" "BKI404" foreign

        // The genuine twin is unchanged and still admitted.
        twin.Compile twin.Bki twin.Consumer |> Helpers.get |> ignore

// Row F3s (BP-R170): structural Disjoint rows under the trusted signer. Each replaces the genuine
// SplitBoth library's Disjoint in its relation section and is re-signed by this process's
// projection signer through the FUZZ re-seal route, so only the import's place check can refuse
// it: a place past the function's arity (BKI223, the signature check), and (BKI255) an unknown
// field of the result, with and without an exclusive fact over it, a whole parameter root (an
// empty path) and an empty field name. The unmodified twin runs 42 source-free.
[<Trait("Category", "TrustBoundary")>]
type StructuralDisjointTrustTests() =
    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``trusted-signer Disjoint rows outside the signature are refused at import``() =
        let root, source = SplitBothLibrary.package 1
        let manifest = Path.Combine(root, "buk.toml")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete source
        File.Delete(Path.Combine(root, "src", "main.buk"))
        let host = Target.admittedHost () |> Helpers.get
        let genuine = Path.Combine(output, "splitmodel.bki")

        let compile (library: string) (text: string) =
            Service.compilePublishedSourceFree
                host
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes text)
                [ StableKey.create "splitmodel" |> Helpers.get, library, true
                  StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]

        // The genuine twin runs 42 source-free.
        let compiled = compile genuine SplitBothLibrary.consumer |> Helpers.get

        let executable =
            NativeSupport.linkPublishedConsumer
                artifact
                compiled.Artifact.Objects
                []
                (Path.Combine(root, "source-free"))

        Assert.Equal(42, Helpers.run executable)

        let genuineBytes = File.ReadAllBytes genuine

        let relation, atoms =
            FuzzBki.relationSections genuineBytes
            |> List.choose (fun section ->
                FuzzBki.archiveSections genuineBytes
                |> List.find (fst >> (=) section)
                |> snd
                |> ProjectionCodec.decodeRelation
                |> Result.toOption
                |> Option.map (fun descriptor -> section, RelationDescriptor.relations descriptor))
            |> List.find (fun (_, atoms) ->
                atoms
                |> List.exists (function
                    | Disjoint _ -> true
                    | _ -> false))

        let left = { Root = ResultRoot; Path = [ "Left" ] }

        let right =
            { Root = ResultRoot
              Path = [ "Right" ] }

        let rows =
            [ "past-arity",
              "BKI223 imported relation/signature mismatch",
              Disjoint(left, { Root = ParameterRoot 1; Path = [] })
              "unknown-field",
              "BKI255",
              Disjoint(
                  left,
                  { Root = ResultRoot
                    Path = [ "Middle" ] }
              )
              "unknown-exclusive-field",
              "BKI255",
              Disjoint(
                  left,
                  { Root = ResultRoot
                    Path = [ "Middle" ] }
              )
              "empty-path", "BKI255", Disjoint({ Root = ParameterRoot 0; Path = [] }, right)
              "empty-field", "BKI255", Disjoint(left, { Root = ResultRoot; Path = [ "" ] }) ]

        let problems = ResizeArray<string>()

        for name, expected, forged in rows do
            let replaced =
                atoms
                |> List.map (function
                    | Disjoint _ -> forged
                    | atom -> atom)
                // The unknown field also published as an exclusive result, so only the result
                // type's field check can refuse it.
                |> fun replaced ->
                    if name = "unknown-exclusive-field" then
                        replaced
                        @ [ ExclusiveBorrow(
                                { Root = ResultRoot
                                  Path = [ "Middle" ] },
                                [ { Root = ParameterRoot 0; Path = [] } ]
                            ) ]
                    else
                        replaced

            match RelationDescriptor.create replaced with
            | Error refused -> problems.Add $"{name}: the descriptor cannot be constructed: %A{refused}"
            | Ok descriptor ->
                let bytes = ProjectionCodec.encodeRelation (Projection.relationSummary descriptor)

                match FuzzBki.reseal (CompilationHost.projectionSigner ()) genuineBytes relation bytes with
                | Error problem -> problems.Add $"{name}: the route could not re-seal: {problem}"
                | Ok image ->
                    let directory = Path.Combine(root, "f3s-" + name)
                    Directory.CreateDirectory directory |> ignore
                    let path = Path.Combine(directory, "splitmodel.bki")
                    File.WriteAllBytes(path, (image: byte array))

                    match compile path SplitBothLibrary.consumer with
                    | Ok _ -> problems.Add $"{name}: admitted"
                    | Error failure ->
                        let text = sprintf "%A" failure

                        if not (text.Contains(expected: string)) then
                            problems.Add $"{name}: refused by another check: {text}"

        Assert.True(problems.Count = 0, String.concat "\n" problems)

// BP-R183 (census rows internal-error/cleanup-export-without-must-drop-BKI201 and
// integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201): a library exports the
// `@cleanup` method of a type without `@must_drop` that is MustDrop by the Shared claim it stores.
// The projection publishes it and the importer admits its cleanup contract (the index verifier's
// owner rule reads MustDrop as the binder's SEM162 does, TV-12), so a consumer that `use`s the type
// runs the imported cleanup and exits 42, natively and in a poison-quarantine-v1 build.
[<Trait("Category", "TrustBoundary")>]
type CleanupExportTrustTests() =
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an exported cleanup of a type MustDrop by its fields imports and runs``() =
        let directory =
            Path.Combine(
                BorrowBaselineLedger.root,
                "roadmap/assessments/borrow-closeout-001/probes/bki201-cleanup-export-without-must-drop"
            )

        let app =
            Helpers.tempKernelSourcePackage (File.ReadAllText(Path.Combine(directory, "main.buk")))

        let library = Path.Combine(Path.GetDirectoryName app, "Lib")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"lib\"\nkind = \"library\"\nroot = \"src\"\nversion = \"0.1.0\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        File.Copy(Path.Combine(directory, "lib.buk"), Path.Combine(library, "src", "lib.buk"))
        File.AppendAllText(Path.Combine(app, "buk.toml"), "lib = { path = \"../Lib\", version = \"0.1.0\" }\n")

        Service.grantResolvedAuthority (Path.Combine(app, "buk.toml")) [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let manifest = Path.Combine(app, "buk.toml")
        let artifact = Service.build manifest (Path.Combine(app, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let instrumented =
            Service.buildWithOptionsFor
                (BuildRequest.ofProcess ()
                 |> BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1")
                { Inspect = false }
                "baseline"
                manifest
                (Path.Combine(app, "oracle"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run instrumented.ExecutablePath)

// rev-c6-3 R1-4 (C6): the Take retention trust cells live here, after FuzzBki in compile
// order, under Category TakeRetention: a re-signed capsule whose published retention row
// is weaker than its body is BKI253 at a source-free consumer, and a bundle whose row set
// is missing, extra, out of range or truncated is refused at admission (IndexVerify).
[<Trait("Category", "TakeRetention")>]
type TakeRetentionImportTrustTests() =
    // rev-c6-3 R1-4: the same refusal through the real import path. `Keep[T]` of the genuine
    // twin (FuzzBki.takeRetentionTwin) retains its `take` list in its `change` stash; a
    // re-signed capsule whose published row drops that retaining position, or drops the row,
    // is refused by the consumer's re-derivation (BKI253) while the genuine twin compiles
    // source-free and runs 42.
    [<Fact; Trait("Category", "TakeRetention"); Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported capsule retention weaker than its body is refused as BKI253 while its twin runs``() =
        let twin = FuzzBki.takeRetentionTwin ()

        match twin.Compile twin.Bki twin.Consumer with
        | Ok compiled ->
            let executable =
                NativeSupport.linkPublishedConsumer
                    twin.Artifact
                    compiled.Artifact.Objects
                    []
                    (Path.Combine(twin.Root, "source-free"))

            Assert.Equal(42, Helpers.run executable)
        | Error failure -> failwithf "the genuine take-retention twin was refused: %A" failure

        let forged name edit =
            let image =
                FuzzBki.resealGeneric (CompilationHost.projectionSigner ()) (File.ReadAllBytes twin.Bki) edit
                |> Helpers.get

            let directory = Path.Combine(twin.Root, "forged-" + name)
            Directory.CreateDirectory directory |> ignore
            let path = Path.Combine(directory, Path.GetFileName twin.Bki)
            File.WriteAllBytes(path, (image: byte array))
            path

        let weaken (definition: GenericDefinition) =
            { definition with
                TakeRetentions =
                    definition.TakeRetentions
                    |> List.map (fun (position, _) -> position, { HandsBack = false; RetainedIn = [] }) }

        let drop (definition: GenericDefinition) = { definition with TakeRetentions = [] }

        for name, edit in [ "weakened", weaken; "dropped", drop ] do
            match twin.Compile (forged name edit) twin.Consumer with
            | Ok _ -> failwith $"a capsule retention {name} below its body was admitted"
            | Error failure -> Assert.Contains("BKI253", sprintf "%A" failure)

    // rev-c6-3 R1-4: the bundle-level refusal through the real import path
    // (Projection.readImage -> admissionInputs -> admit, which runs IndexVerify). The fixture
    // bundle gains a `Stash(change stash, take owner)` function over a move-only Cell, so its
    // expected retention set is exactly [1]: the genuine row admits; a missing row, an extra
    // row and an out-of-range retaining position are refused, and so is a re-signed bundle
    // whose declaration row is textually truncated behind a valid seal (BKI113).
    [<Fact; Trait("Category", "TakeRetention"); Trait("Category", "Projection")>]
    member _.``a bundle with a missing, extra, out-of-range or truncated retention row is refused at import``() =
        let fixture = ProjectionFixture.input ()
        let cellKey = ProjectionFixture.key "model/core/type/cell"
        let stashKey = ProjectionFixture.key "model/core/function/stash"

        let parameter name mode =
            { Name = name
              Role = Ordinary
              Mode = mode
              TypeKey = cellKey }

        let stash retentions =
            let next = fixture.Declarations |> List.find (fun row -> row.Name = "Next")

            match next.Shape with
            | FunctionDeclaration function' ->
                { next with
                    DeclarationKey = stashKey
                    Name = "Stash"
                    Shape =
                        FunctionDeclaration
                            { function' with
                                HasReceiver = false
                                Parameters = [ parameter "stash" Change; parameter "owner" Take ]
                                TakeRetentions = retentions }
                    Relations = []
                    CodeSymbol = Some(Projection.codeSymbol stashKey) }
            | _ -> failwith "unreachable"

        let input retentions =
            let declarations =
                fixture.Declarations
                |> List.map (fun row ->
                    match row.Shape with
                    | TypeDeclaration shape when row.Name = "Cell" ->
                        { row with
                            Shape = TypeDeclaration { shape with MoveOnlyRoot = true } }
                    | _ -> row)

            { fixture with
                Declarations = declarations @ [ stash retentions ] }

        let root =
            Path.Combine(Path.GetTempPath(), "buk-retention-import-" + System.Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore

        let admitBytes name (bytes: byte array) =
            let path = Path.Combine(root, name + ".bki")
            File.WriteAllBytes(path, bytes)

            Projection.readImage path
            |> Result.bind (
                Projection.admissionInputs ProjectionFixture.verifier ProjectionFixture.package ProjectionFixture.cohort
                >> Projection.admit
            )

        let admit name retentions =
            let path = Path.Combine(root, name + ".bki")

            Projection.emit ProjectionFixture.trust path (input retentions)
            |> ProjectionFixture.get
            |> ignore

            Projection.readImage path
            |> Result.bind (
                Projection.admissionInputs ProjectionFixture.verifier ProjectionFixture.package ProjectionFixture.cohort
                >> Projection.admit
            )

        let genuine =
            [ 1,
              { HandsBack = false
                RetainedIn = [ 0 ] } ]

        admit "genuine" genuine |> ProjectionFixture.get |> ignore

        // The producer's emit verifies the same index, so a forged bundle is made the way a
        // hostile producer would: emit the genuine bundle, rewrite Stash's retention rows in
        // its declarations section, and re-seal it under the fixture signer (resealNamed).
        let forged name retentions =
            let edit (bytes: byte array) =
                bytes
                |> ProjectionCodec.decodeDeclarations
                |> ProjectionFixture.get
                |> List.map (fun row ->
                    match row.Shape with
                    | FunctionDeclaration function' when row.Name = "Stash" ->
                        { row with
                            Shape =
                                FunctionDeclaration
                                    { function' with
                                        TakeRetentions = retentions } }
                    | _ -> row)
                |> ProjectionCodec.encodeDeclarations

            FuzzBki.resealNamed
                ProjectionFixture.trust
                (File.ReadAllBytes(Path.Combine(root, "genuine.bki")))
                "declarations"
                edit
            |> Helpers.get
            |> admitBytes name

        let refused name retentions =
            match forged name retentions with
            | Error(VerificationFailed message) -> Assert.Contains("invalid callable contract", message)
            | other -> failwithf "%s: a forged retention row was admitted: %A" name other

        refused "missing" []

        refused
            "extra"
            [ 0, { HandsBack = false; RetainedIn = [] }
              1,
              { HandsBack = false
                RetainedIn = [ 0 ] } ]

        refused
            "range"
            [ 1,
              { HandsBack = false
                RetainedIn = [ 2 ] } ]

        // Truncated: the genuine bundle re-sealed over a declarations section whose Stash row
        // ends before its retention field (the seal and signature stay the producer's).
        let genuineBytes = File.ReadAllBytes(Path.Combine(root, "genuine.bki"))
        let sections = FuzzBki.archiveSections genuineBytes

        let manifest =
            sections
            |> List.find (fst >> (=) "manifest")
            |> snd
            |> ProjectionCodec.decodeManifest
            |> ProjectionFixture.get

        let truncated (bytes: byte array) =
            let lines = (System.Text.Encoding.UTF8.GetString bytes).Split('\n')

            lines
            |> Array.map (fun line ->
                if line.Contains(StableKey.value stashKey) then
                    let fields = line.Split('\t')

                    let shape =
                        fields[5]
                        |> System.Convert.FromBase64String
                        |> System.Text.Encoding.UTF8.GetString

                    Assert.Contains("|1=0:0", shape)

                    fields[5] <-
                        System.Convert.ToBase64String(
                            System.Text.Encoding.UTF8.GetBytes(shape.Substring(0, shape.LastIndexOf '|'))
                        )

                    System.String.Join("\t", fields)
                else
                    line)
            |> String.concat "\n"
            |> System.Text.Encoding.UTF8.GetBytes

        let body =
            sections
            |> List.filter (fst >> (<>) "manifest")
            |> List.map (fun (name, bytes) ->
                if name = "declarations" then
                    name, truncated bytes
                else
                    name, bytes)

        let manifestBytes =
            ProjectionCodec.encodeManifest
                ProjectionFixture.trust
                manifest.Package
                manifest.Cohort
                manifest.PublicContract
                (body |> List.map (fun (name, bytes) -> name, ContentHash.ofBytes bytes))

        let forgedImage =
            ProjectionCodec.encodeArchive (("manifest", manifestBytes) :: body)
            |> ProjectionFixture.get

        match admitBytes "truncated" forgedImage with
        | Error(Malformed message) -> Assert.Contains("BKI113 invalid declaration", message)
        | other -> failwithf "a truncated retention row was admitted: %A" other

        Directory.Delete(root, true)
