// What this file is:
// The `bki-relation` fuzz target of BORROW-CORE-001 T2.14: relation descriptor rows as a
// `.bki` relation section carries them, generated and mutated, and decoded by the production
// admission owner `ProjectionCodec.decodeRelation`; plus the genuine library twin whose
// source-free consumers must still admit, run and reject their violation.
// What it does:
// Draws one to four relation atoms over boundary places (result, receiver, environment and
// parameter roots with short paths), renders them as rows and mutates them: hostile structure
// (empty source lists, overlapping disjoint places, an exclusive fact beside an overlapping shared
// or differently sourced exclusive fact), noncanonical spelling (order, duplicates) and raw text
// damage (bytes flipped, deleted or inserted; framing broken). A decode must never throw. An
// admitted descriptor must satisfy this file's own statement of the structural invariants and
// must round-trip through the canonical encoding unchanged.
// The FN2/CRS1 exchange twin (FUZZ rows L1 and L3) adds re-sealed variants that retarget a
// published prior payload and forge Change-source retentions; the same oracles must hold.
// Why and how:
// Relation sections are content-addressed and signed (FN7): only a producer that can sign may
// place bytes in a bundle, and every such byte string reaches the consumer through
// `decodeRelation` (the relation load re-derives the identity from the decoded descriptor). So
// the decode owner is the one structural gate between producer bytes and an admitted contract,
// and this target fuzzes it directly. The invariants are restated here from
// compiler/borrow-solver.md and language/borrowing.md, not called from RelationDescriptor, so a
// removed admission check (the BKI201 control) is visible as an admitted invalid descriptor.
// Canonical spelling (BKI117) changes no fact, so a fail-closed oracle cannot observe its removal.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Project
open Buk.Compiler
open Buk.Semantics
open Xunit

module internal FuzzBki =

    let target = "bki-relation"

    type Case =
        { Rows: string list
          Bytes: byte array
          Shapes: string list }

    let private pick (random: Random) (values: 'a array) = values[random.Next values.Length]
    let private chance (random: Random) percent = random.Next 100 < percent

    let private place (random: Random) =
        { Root =
            pick
                random
                [| ResultRoot
                   ResultRoot
                   ReceiverRoot
                   EnvironmentRoot
                   ParameterRoot 0
                   ParameterRoot 1
                   ParameterRoot 2 |]
          Path = [ for _ in 1 .. pick random [| 0; 0; 1; 2 |] -> pick random [| "Bytes"; "Count"; "S" |] ] }

    let private sources (random: Random) =
        [ for _ in 1 .. random.Next(1, 4) -> place random ]
        |> List.distinct
        |> List.sort

    let private atom (random: Random) =
        match random.Next 11 with
        | 0 -> Owned(place random)
        | 1
        | 2 -> SharedBorrow(place random, sources random)
        | 3
        | 4 -> ExclusiveBorrow(place random, sources random)
        | 5 -> BackedBy(place random, sources random)
        | 6 -> Disjoint(place random, place random)
        | 7 -> GenerationBound(place random, place random)
        | 8 ->
            InvalidatedBy(
                place random,
                pick random [| NextChange(place random); Reset(place random); Release(place random) |]
            )
        // FN2 (FUZZ row L1): the prior payload atom, over any places; admission checks its target and
        // source against the signature, so a drawn row is mostly refused there.
        | 9 -> PriorBackedBy(place random, place random)
        | _ -> CrossingRequirement(place random, pick random [| SendRequired; ShareRequired; NoSuspendRequired |])

    let private render relations =
        relations |> List.map RelationAtom.render

    let private frame (rows: string list) =
        Encoding.UTF8.GetBytes((rows |> String.concat "\n") + "\n")

    let private canonical (rows: string list) =
        rows
        |> List.distinct
        |> List.sortWith (fun l r -> StringComparer.Ordinal.Compare(l, r))

    let draw (random: Random) : Case =
        let shapes = ResizeArray<string>()
        let relations = [ for _ in 1 .. random.Next(1, 5) -> atom random ]

        // Hostile structure: an otherwise well-formed row set that violates one invariant.
        let relations =
            if chance random 45 then
                let p = place random
                let q = { p with Path = p.Path @ [ "S" ] }

                let hostile, name =
                    match random.Next 5 with
                    | 0 -> [ ExclusiveBorrow(p, []) ], "empty-exclusive-sources"
                    | 1 -> [ SharedBorrow(p, []) ], "empty-shared-sources"
                    | 2 -> [ Disjoint(p, q) ], "overlapping-disjoint"
                    | 3 ->
                        [ ExclusiveBorrow(p, sources random); SharedBorrow(q, sources random) ],
                        "exclusive-beside-shared"
                    | _ ->
                        [ ExclusiveBorrow(p, [ { Root = ParameterRoot 0; Path = [] } ])
                          ExclusiveBorrow(q, [ { Root = ParameterRoot 1; Path = [] } ]) ],
                        "exclusive-split-sources"

                shapes.Add $"hostile={name}"
                relations @ hostile
            else
                relations

        for relation in relations do
            shapes.Add("atom=" + (RelationAtom.render relation).Split('|')[0])

        let rows = canonical (render relations)

        // Noncanonical spelling of the same facts.
        let rows =
            if chance random 15 && rows.Length > 1 then
                shapes.Add "spelling=reordered"
                List.rev rows
            elif chance random 10 then
                shapes.Add "spelling=duplicate"
                rows @ [ rows.Head ]
            else
                rows

        let bytes = frame rows

        // Raw damage of the framed text.
        let bytes =
            if chance random 20 then
                shapes.Add "damage=bytes"
                let copy = Array.copy bytes
                let index = random.Next copy.Length

                match random.Next 4 with
                | 0 ->
                    copy[index] <- byte (random.Next 256)
                    copy
                | 1 -> Array.append copy[.. index - 1] copy[index + 1 ..]
                | 2 ->
                    Array.concat
                        [ copy[.. index - 1]
                          [| pick random [| byte '|'; byte ','; byte '/'; byte '\n' |] |]
                          copy[index..] ]
                | _ -> copy[.. copy.Length - 2]
            else
                bytes

        { Rows = rows
          Bytes = bytes
          Shapes = List.ofSeq shapes }

    // ---- Independent structural invariants ----

    let private overlaps (left: BoundaryPlace) (right: BoundaryPlace) =
        let rec prefix a b =
            match a, b with
            | [], _ -> true
            | x :: xs, y :: ys -> x = y && prefix xs ys
            | _ -> false

        left.Root = right.Root
        && (prefix left.Path right.Path || prefix right.Path left.Path)

    /// The first structural invariant an admitted descriptor's relations violate, if any.
    let violation (relations: BoundaryRelation list) =
        let sourced =
            relations
            |> List.choose (function
                | SharedBorrow(place, sources) -> Some("shared", place, Set.ofList sources)
                | ExclusiveBorrow(place, sources) -> Some("exclusive", place, Set.ofList sources)
                | BackedBy(place, sources) -> Some("backed", place, Set.ofList sources)
                | _ -> None)

        [ for kind, place, sources in sourced do
              if sources.IsEmpty then
                  yield $"{kind} fact over {RelationAtom.ofPlace place} names no source"

          for relation in relations do
              match relation with
              | Disjoint(left, right) when overlaps left right ->
                  yield $"disjoint places {RelationAtom.ofPlace left} and {RelationAtom.ofPlace right} overlap"
              | _ -> ()

          // FN3 stage 2 class B (BP-R114, language/borrowing.md): a shared fact on the exact same
          // place with sources disjoint from the exclusive fact's is the ratified mixed-authority
          // pair; every other overlap of a shared fact with an exclusive one is contradictory.
          for kind, place, sources in sourced do
              if kind = "exclusive" then
                  for otherKind, other, otherSources in sourced do
                      if overlaps place other then
                          let classB =
                              other = place
                              && not (
                                  otherSources
                                  |> Set.exists (fun shared -> sources |> Set.exists (overlaps shared))
                              )

                          if otherKind = "shared" && not classB then
                              yield $"exclusive fact over {RelationAtom.ofPlace place} overlaps a shared fact"
                          elif otherKind = "exclusive" && otherSources <> sources then
                              yield $"exclusive facts over {RelationAtom.ofPlace place} name different sources"

          for relation in relations do
              for place in RelationDescriptor.places relation do
                  match place.Root with
                  | ParameterRoot index when index < 0 -> yield $"negative parameter {index}"
                  | _ -> () ]
        |> List.tryHead

    let checkBytes (bytes: byte array) =
        match
            (try
                Ok(ProjectionCodec.decodeRelation bytes)
             with error ->
                 Error error)
        with
        | Error error -> Some("exception", $"{error.GetType().Name}: {error.Message}")
        | Ok(Error _) -> None
        | Ok(Ok descriptor) ->
            let relations = RelationDescriptor.relations descriptor

            match violation relations with
            | Some problem -> Some("admitted-invalid", problem)
            | None ->
                let encoded =
                    ProjectionCodec.encodeRelation
                        { Hash = ContentHash.ofBytes bytes
                          Descriptor = descriptor }

                match ProjectionCodec.decodeRelation encoded with
                | Ok again when RelationDescriptor.relations again = relations -> None
                | other -> Some("unstable", sprintf "admitted descriptor does not round-trip: %A" other)

    let check (case: Case) = checkBytes case.Bytes

    let shrink (keep: Case -> bool) (case: Case) =
        // Damaged bytes are minimised as they are; a row set drops rows while the oracle still fails.
        if case.Bytes <> frame case.Rows then
            case
        else
            let rows =
                FuzzCore.shrinkList
                    (fun rows ->
                        not rows.IsEmpty
                        && keep
                            { case with
                                Rows = rows
                                Bytes = frame rows })
                    case.Rows

            { case with
                Rows = rows
                Bytes = frame rows }

    let witness (case: Case) =
        let text = Encoding.UTF8.GetString case.Bytes

        "bytes as text, one row per line (a final newline frames the set):"
        + Environment.NewLine
        + text

    let cover (case: Case) = case.Shapes

    let run options =
        FuzzCore.run options draw check shrink witness cover

    // ---- The genuine twin ----

    /// A built twin: the library's .bki, its consumer and violating consumer, and a compiler of
    /// source-free consumers against a (possibly re-sealed) copy of that .bki.
    type Twin =
        { Root: string
          Artifact: BuildArtifact
          Bki: string
          Consumer: string
          Violation: string
          Compile: string -> string -> Result<SourceFreeConsumerCompilation, SourceFreeConsumerFailure> }

    // A one-library twin: library `name` (module file `src/<file>.buk`) built from
    // `librarySourceText` with its consumer, which must run 42. A Std.Kernel twin (`kernel`)
    // builds inside a kernel package with its grant and also passes the kernel's .bki to its
    // source-free consumers. Deletes both sources and returns the library's .bki and a compiler of
    // source-free consumers.
    let private twinOf
        (name: string)
        (file: string)
        (kernel: bool)
        (librarySourceText: string)
        (consumer: string)
        (violation: string)
        (request: BuildRequest option)
        =
        let root =
            if kernel then
                Helpers.tempKernelSourcePackage consumer
            else
                Helpers.tempSourcePackage consumer

        let library = Path.Combine(root, name)
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", file + ".buk")

        File.WriteAllText(librarySource, librarySourceText)

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            $"[package]\nname = \"{name}\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")

        // A kernel package's manifest already ends in its [dependencies] table.
        File.AppendAllText(
            manifest,
            (if kernel then "" else "\n[dependencies]\n")
            + $"{name} = {{ path = \"{name}\" }}\n"
        )

        if kernel then
            Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
            |> Helpers.get
            |> ignore

        let output = Path.Combine(root, "out")

        let artifact =
            match request with
            | None -> Service.build manifest output
            | Some request -> Service.buildWithOptionsFor request { Inspect = false } "baseline" manifest output
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        let bki = Path.Combine(output, name + ".bki")

        let kernelPackages =
            if kernel then
                [ StableKey.create "Buk.Std.Kernel" |> Helpers.get, Path.Combine(output, "Buk.Std.Kernel.bki"), true ]
            else
                []

        // A source-free consumer compiled with the twin's own request: the oracle twin's consumer
        // is built under the oracle (BP-R139), so its objects carry the instrumentation anchor.
        let compile (bkiPath: string) (source: string) =
            let packages =
                (StableKey.create name |> Helpers.get, bkiPath, true) :: kernelPackages

            let target = Target.admittedHost () |> Helpers.get

            match request with
            | None ->
                Service.compilePublishedSourceFree
                    target
                    (SourceFileId.create 1)
                    (Encoding.UTF8.GetBytes source)
                    packages
            | Some request ->
                match Buk.SourceSyntax.Text.admit (SourceFileId.create 1) (Encoding.UTF8.GetBytes source) with
                | Error problem -> failwithf "consumer source refused: %A" problem
                | Ok text ->
                    Service.compilePublishedPackageSourceFreeWithOptimizationFor
                        request
                        "baseline"
                        target
                        (Buk.SourceSyntax.PackageSources.single "" "" text)
                        packages

        { Root = root
          Artifact = artifact
          Bki = bki
          Consumer = consumer
          Violation = violation
          Compile = compile }

    /// A real library with an any-source exclusive result and a shared view, built from source;
    /// its source-free consumer admits and runs 42, and a consumer that reads a listed source while
    /// the result is live is rejected (SEM202). Returns the library's .bki and a compiler of
    /// source-free consumers against it.
    let genuineTwinWith (request: BuildRequest option) =
        twinOf
            "picks"
            "pick"
            false
            "module Picks.Pick; export struct Buffer { Bytes: [u8; 4]; export func First(self): u8 { return self.Bytes[0]; } export func Set(change self, value: u8) { self.Bytes[0] = value; } } export func Make(seed: u8): Buffer { return Buffer { Bytes: [seed; 4] }; } export func Pick(change left: Buffer, change right: Buffer, first: bool): MutableSpan[u8] { if first { return left.Bytes.AsMutableSpan(); } return right.Bytes.AsMutableSpan(); } export func PickView(left: Buffer, right: Buffer, first: bool): Span[u8] [relation result = .SharedFrom(left, right)] { if first { return left.Bytes.AsSpan(); } return right.Bytes.AsSpan(); }"
            "module Main; import Picks.Pick.{Buffer, Make, Pick, PickView}; export func Main(): i32 { var left = Make(1); var right = Make(2); let first = Pick(change left, change right, true); let firstCount = i32.Truncate(first.Count()); left.Set(10); right.Set(20); let seen = PickView(left, right, true); let seenCount = i32.Truncate(seen.Count()); return i32.From(left.First()) + i32.From(right.First()) + firstCount + seenCount + 4; }"
            "module Main; import Picks.Pick.{Make, Pick}; export func Main(): i32 { var left = Make(1); var right = Make(2); let picked = Pick(change left, change right, true); let peek = right.First(); if picked.Count() == 4 { return 42; } return i32.From(peek); }"
            request

    /// The generic twin of BP-R170 (FN7 capsule cross-check): `Pick[T]` ships an executable
    /// capsule whose body returns an exclusive span of `left.Bytes` or `right.Bytes`, so its
    /// published contract (an exclusive and a backing fact over both) is re-derivable from the
    /// capsule. Its consumer runs 42; its violation reads `right` while the result is live.
    let genericTwin () =
        twinOf
            "picks"
            "pick"
            false
            "module Picks.Pick; export struct Buffer { Bytes: [u8; 4]; export func First(self): u8 { return self.Bytes[0]; } export func Set(change self, value: u8) { self.Bytes[0] = value; } } export func Make(seed: u8): Buffer { return Buffer { Bytes: [seed; 4] }; } export func Pick[T](change left: Buffer, change right: Buffer, first: bool, marker: T): MutableSpan[u8] { if first { return left.Bytes.AsMutableSpan(); } return right.Bytes.AsMutableSpan(); }"
            "module Main; import Picks.Pick.{Make, Pick}; export func Main(): i32 { var left = Make(1); var right = Make(2); let picked = Pick[i32](change left, change right, true, 0); let count = i32.Truncate(picked.Count()); left.Set(10); right.Set(20); return i32.From(left.First()) + i32.From(right.First()) + count + 8; }"
            "module Main; import Picks.Pick.{Make, Pick}; export func Main(): i32 { var left = Make(1); var right = Make(2); let picked = Pick[i32](change left, change right, true, 0); let peek = right.First(); if picked.Count() == 4 { return 42; } return i32.From(peek); }"
            None

    /// The retention twin of the FN7 trust cells (rev-final-s3 F1): `Keep[T]` stores its view
    /// argument into its Change slot, so its published contract retains `s` in `slot`. Its
    /// consumer runs 42; its violation writes the viewed array while the slot still holds it.
    let retentionTwinWith (request: BuildRequest option) =
        twinOf
            "keeps"
            "keep"
            false
            "module Keeps.Keep; export func Keep[T](change slot: [Span[u8]; 1], s: Span[u8], marker: T) { slot[0] = s; }"
            "module Main; import Keeps.Keep.{Keep}; export func Main(): i32 { var a: [u8; 4] = [40; 4]; let b: [u8; 4] = [1; 4]; var slot: [Span[u8]; 1] = [b.AsSpan()]; Keep[i32](change slot, a.AsSpan(), 0); return i32.Truncate(slot[0].Count()) + 38; }"
            "module Main; import Keeps.Keep.{Keep}; export func Main(): i32 { var a: [u8; 4] = [40; 4]; let b: [u8; 4] = [1; 4]; var slot: [Span[u8]; 1] = [b.AsSpan()]; Keep[i32](change slot, a.AsSpan(), 0); a[0] = 7; return i32.Truncate(slot[0].Count()) + 38; }"
            request

    /// The FR1 failure twin of the FN7 trust cells (rev-final-s3 F1): `Fault[T]` fails with a
    /// view of its input, so its published contract carries the failure facts over `s`. Its
    /// consumer runs 42; its violation writes the array while the caught view is live.
    let failureTwinWith (request: BuildRequest option) =
        twinOf
            "faults"
            "fault"
            false
            "module Faults.Fault; export func Fault[T](s: Span[u8], marker: T): Span[u8] fails Span[u8] { fail s; }"
            "module Main; import Faults.Fault.{Fault}; export func Main(): i32 { var a: [u8; 4] = [42; 4]; let e = Fault[i32](a.AsSpan(), 0) catch { s => s, }; let n = i32.Truncate(e.Count()); a[0] = 1; return n + 38; }"
            "module Main; import Faults.Fault.{Fault}; export func Main(): i32 { var a: [u8; 4] = [42; 4]; let e = Fault[i32](a.AsSpan(), 0) catch { s => s, }; a[0] = 1; return i32.Truncate(e.Count()) + 38; }"
            request

    /// The C6 TakeRetention capsule twin (rev-c6-3 R1-4): `Keep[T]` replaces its `change`
    /// stash with a holder of its `take` list, so its capsule's published retention row is
    /// `[1 = retained in 0]`, re-derivable from the shipped body (BKI253). Its consumer
    /// runs 42, the reclaimed stash included.
    let takeRetentionTwin () =
        let consumer =
            "module Main; import Saves.Save.{Holder, Keep, Plain}; func Make(in storage: Allocator): List[i32] { var xs = List[i32].Create(2) catch { _ => trap, }; xs.AddReserved(1); return xs; } export func Main(in storage: Allocator): i32 { var p = Plain { Held: Holder { L: Make() } }; Keep[i32](change p, take Make(), 7); return 42; }"

        twinOf
            "saves"
            "save"
            true
            "module Saves.Save; export struct Holder { L: List[i32]; } export struct Plain { Held: Holder; } export func Keep[T](change stash: Plain, take l: List[i32], tag: T) { stash = Plain { Held: Holder { L: take l } }; }"
            consumer
            consumer
            None

    let genuineTwin () = genuineTwinWith None

    // ---- The re-sealed descriptor route (P2-1 of the FUZZ member review) ----
    //
    // Byte damage to a whole archive is refused by its section hashes (BKI301) before structural
    // descriptor admission runs, so it proves the seal, not the descriptor gate. This route
    // replaces one relation section of the genuine library with a mutated descriptor and re-seals
    // the archive as its producer would: the section is renamed by its new content hash, every
    // reference to the old relation identity is rewritten, the public contract is recomputed and
    // the manifest is signed by this process's projection signer (the one the in-process
    // consumer trusts). A source-free consumer then reaches the production decoder, the relation
    // identity check and declaration admission with the mutated contract.

    /// The sections of a canonical archive image (ProjectionCodec.encodeArchive's layout).
    let archiveSections (image: byte array) =
        use stream = new MemoryStream(image, false)
        use reader = new BinaryReader(stream)
        reader.ReadBytes ProjectionCodec.magic.Length |> ignore
        let count = reader.ReadInt32()

        [ for _ in 1..count do
              let name = Encoding.UTF8.GetString(reader.ReadBytes(int (reader.ReadUInt16())))
              let offset = reader.ReadInt64()
              let length = reader.ReadInt32()
              reader.ReadBytes 64 |> ignore
              yield name, offset, length ]
        |> List.map (fun (name, offset, length) -> name, Array.sub image (int offset) length)

    let private relationPrefix = "relations/"

    /// The relation section names of an archive image.
    let relationSections (image: byte array) =
        archiveSections image
        |> List.map fst
        |> List.filter (fun name -> name.StartsWith(relationPrefix, StringComparison.Ordinal))

    // Latin-1 maps every byte to one char and back, so a text replace keeps all other bytes.
    let private replaceText (bytes: byte array) (oldText: string) (newText: string) =
        let text = Encoding.Latin1.GetString bytes

        if text.Contains(oldText, StringComparison.Ordinal) then
            Some(Encoding.Latin1.GetBytes(text.Replace(oldText, newText, StringComparison.Ordinal)))
        else
            None

    // The content address a section name ends in (`relations/<hash>`, `generics/<hash>`,
    // `targets/<triple>/<hash>`), or None for a named section (`declarations`, ...).
    let private addressOf (name: string) =
        match name.LastIndexOf '/' with
        | index when index >= 0 -> Some(name.Substring(index + 1))
        | _ -> None

    // The archive of `body` (every section but the manifest) sealed by `signer` as its producer
    // would: the public contract recomputed from the sections and every reference re-hashed.
    let private sealSections (signer: ProjectionSigner) (image: byte array) (body: (string * byte array) list) =
        let body =
            body
            |> List.sortWith (fun (left, _) (right, _) -> StringComparer.Ordinal.Compare(left, right))

        let section name =
            match body |> List.tryFind (fst >> (=) name) with
            | Some(_, bytes) -> Ok bytes
            | None -> Error(MissingSection name)

        let sealWith (manifest: BundleManifest) =
            section "modules"
            |> Result.bind ProjectionCodec.decodeModules
            |> Result.bind (fun modules ->
                section "declarations"
                |> Result.bind ProjectionCodec.decodeDeclarations
                |> Result.bind (fun declarations ->
                    section "type-applications"
                    |> Result.bind ProjectionCodec.decodeTypeApplications
                    |> Result.bind (fun typeApplications ->
                        section "fixed-arrays"
                        |> Result.bind ProjectionCodec.decodeFixedArrays
                        |> Result.bind (fun fixedArrays ->
                            section "conformances"
                            |> Result.bind ProjectionCodec.decodeConformances
                            |> Result.bind (fun conformances ->
                                section "conformance-index"
                                |> Result.bind ProjectionConformanceIndex.decode
                                |> Result.bind (fun conformanceIndex ->
                                    let relationHashes =
                                        ProjectionCompanions.declarationRelationHashes declarations
                                        @ (conformances
                                           |> List.collect _.AssociatedItems
                                           |> List.choose (function
                                               | _, AssociatedRelationContract hash -> Some hash
                                               | _ -> None))

                                    let publicContract =
                                        ProjectionCompanions.publicContractHash
                                            modules
                                            declarations
                                            typeApplications
                                            fixedArrays
                                            (ProjectionCodec.encodeConformances conformances)
                                            (ProjectionConformanceIndex.encode conformanceIndex)
                                            relationHashes

                                    let references =
                                        body |> List.map (fun (name, bytes) -> name, ContentHash.ofBytes bytes)

                                    let manifestBytes =
                                        ProjectionCodec.encodeManifest
                                            signer
                                            manifest.Package
                                            manifest.Cohort
                                            publicContract
                                            references

                                    ProjectionCodec.encodeArchive (("manifest", manifestBytes) :: body)))))))

        archiveSections image
        |> List.find (fst >> (=) "manifest")
        |> snd
        |> ProjectionCodec.decodeManifest
        |> Result.bind sealWith
        |> Result.mapError (sprintf "%A")

    // A generic capsule nests its definitions' relation lists in encoded text, so it is
    // rewritten structurally: decoded, its relation identities renamed, and re-encoded.
    let private renameCapsule (name: string) (bytes: byte array) (renames: (string * string) list) =
        let rename hash =
            renames
            |> List.tryFind (fst >> (=) (ContentHash.value hash))
            |> Option.bind (snd >> ContentHash.tryParse)
            |> Option.defaultValue hash

        match addressOf name |> Option.bind ContentHash.tryParse with
        | Some hash when name.StartsWith("generics/", StringComparison.Ordinal) ->
            match ProjectionCodec.decodeGeneric hash bytes with
            | Ok capsule ->
                { capsule with
                    RelationInputs = capsule.RelationInputs |> List.map rename
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Relations = definition.Relations |> List.map rename }) }
                |> ProjectionCodec.encodeGeneric
            | Error problem -> failwithf "genuine capsule %s refused: %A" name problem
        | _ -> bytes

    // Applies identity renames until no section changes: a renamed address is itself a rename.
    let rec private settle (renames: (string * string) list) (current: (string * byte array) list) =
        let step =
            current
            |> List.map (fun (name, bytes) ->
                let rewritten =
                    renames
                    |> List.fold
                        (fun bytes (before, after) -> replaceText bytes before after |> Option.defaultValue bytes)
                        (renameCapsule name bytes renames)

                if rewritten = bytes then
                    (name, bytes), None
                else
                    match addressOf name with
                    | Some address ->
                        let renamed = ContentHash.value (ContentHash.ofBytes rewritten)

                        (name.Substring(0, name.Length - address.Length) + renamed, rewritten), Some(address, renamed)
                    | None -> (name, rewritten), None)

        let next = step |> List.map fst
        let cascaded = step |> List.choose snd

        if cascaded.IsEmpty then next else settle cascaded next

    /// `image` with relation section `relationName` replaced by `replacement` and re-sealed by
    /// `signer`, as its producer would emit it: every section that names the old relation
    /// identity is rewritten, and a rewritten content-addressed section (a generic capsule whose
    /// definition lists the relation) is renamed by its new content hash, which cascades into
    /// the sections that name it (the declaration's capsule reference). Error names a step the
    /// route cannot re-seal (never a consumer verdict).
    let reseal (signer: ProjectionSigner) (image: byte array) (relationName: string) (replacement: byte array) =
        let sections = archiveSections image
        let oldHash = relationName.Substring relationPrefix.Length
        let newHash = ContentHash.value (ContentHash.ofBytes replacement)
        let newName = relationPrefix + newHash

        let others =
            sections
            |> List.filter (fun (name, _) -> name <> "manifest" && name <> relationName)

        let body =
            (if others |> List.exists (fst >> (=) newName) then
                 []
             else
                 [ newName, replacement ])
            @ settle [ oldHash, newHash ] others

        if oldHash = newHash then
            Error "the replacement is the genuine section"
        else
            sealSections signer image body

    /// `image` with every generic capsule's definitions rewritten by `edit` and re-sealed by
    /// `signer`: a changed capsule is renamed by its new content hash and the rename cascades
    /// into the sections that name it (as `reseal`). A capsule `edit` leaves unchanged keeps
    /// its genuine bytes.
    let resealGeneric (signer: ProjectionSigner) (image: byte array) (edit: GenericDefinition -> GenericDefinition) =
        let sections = archiveSections image

        let edited =
            sections
            |> List.filter (fun (name, _) -> name <> "manifest")
            |> List.map (fun (name, bytes) ->
                match addressOf name |> Option.bind ContentHash.tryParse with
                | Some hash when name.StartsWith("generics/", StringComparison.Ordinal) ->
                    match ProjectionCodec.decodeGeneric hash bytes with
                    | Ok capsule ->
                        let definitions = capsule.Definitions |> List.map edit

                        if definitions = capsule.Definitions then
                            (name, bytes), None
                        else
                            let replacement =
                                { capsule with
                                    Definitions = definitions }
                                |> ProjectionCodec.encodeGeneric

                            let renamed = ContentHash.value (ContentHash.ofBytes replacement)
                            let address = name.Substring(name.LastIndexOf '/' + 1)

                            (name.Substring(0, name.Length - address.Length) + renamed, replacement),
                            Some(address, renamed)
                    | Error problem -> failwithf "genuine capsule %s refused: %A" name problem
                | _ -> (name, bytes), None)

        let renames = edited |> List.choose snd

        if renames.IsEmpty then
            Error "the edit changed no generic capsule"
        else
            sealSections signer image (settle renames (edited |> List.map fst))

    /// `image` with its named (not content-addressed) section `name` rewritten by `edit` and
    /// re-sealed by `signer`.
    let resealNamed (signer: ProjectionSigner) (image: byte array) (name: string) (edit: byte array -> byte array) =
        archiveSections image
        |> List.filter (fst >> (<>) "manifest")
        |> List.map (fun (section, bytes) ->
            if section = name then
                section, edit bytes
            else
                section, bytes)
        |> sealSections signer image

    /// One re-sealed variant: the family that made it, the relation section it replaces and the
    /// replacement bytes (the same for the production and the oracle twin: a relation section is
    /// content-addressed, so both libraries name it alike).
    type Variant =
        { Family: string
          Relation: string
          Bytes: byte array }

    /// Variant `index` of a run seeded `seed` over the genuine archive `image`. The families
    /// mutate the genuine descriptor (drop or add a source, swap shared and exclusive, drop or add
    /// a row, move a place) and render it canonically, so most variants reach structural admission;
    /// `drawn` replaces the section with a drawn hostile case, `section-flip` flips one bit of the
    /// genuine section and re-seals it (decoder damage behind a valid seal).
    let variant (image: byte array) seed index =
        let random = FuzzCore.caseRandom seed index
        let relation = pick random (Array.ofList (relationSections image))

        let genuine = archiveSections image |> List.find (fst >> (=) relation) |> snd

        let atoms =
            match ProjectionCodec.decodeRelation genuine with
            | Ok descriptor -> RelationDescriptor.relations descriptor
            | Error problem -> failwithf "genuine relation section %s refused: %A" relation problem

        let rendered atoms =
            atoms |> List.map RelationAtom.render |> canonical |> frame

        let withSources (relation: BoundaryRelation) change =
            match relation with
            | SharedBorrow(target, sources) -> Some(SharedBorrow(target, change sources))
            | ExclusiveBorrow(target, sources) -> Some(ExclusiveBorrow(target, change sources))
            | BackedBy(target, sources) -> Some(BackedBy(target, change sources))
            | _ -> None

        let at (atoms: BoundaryRelation list) =
            let position = random.Next atoms.Length
            position, atoms[position]

        let replaceAt position value atoms =
            atoms |> List.mapi (fun i relation -> if i = position then value else relation)

        let family, bytes =
            match random.Next 8 with
            | 0 ->
                let position, chosen = at atoms

                match withSources chosen (List.filter (fun _ -> random.Next 2 = 0)) with
                | Some changed -> "drop-source", rendered (replaceAt position changed atoms)
                | None -> "drop-row", rendered (atoms |> List.removeAt position)
            | 1 ->
                let position, chosen = at atoms
                let extra = place random

                match withSources chosen (fun sources -> List.sort (List.distinct (extra :: sources))) with
                | Some changed -> "add-source", rendered (replaceAt position changed atoms)
                | None -> "add-row", rendered (atoms @ [ atom random ])
            | 2 ->
                let swapped =
                    atoms
                    |> List.map (function
                        | SharedBorrow(target, sources) -> ExclusiveBorrow(target, sources)
                        | ExclusiveBorrow(target, sources) -> SharedBorrow(target, sources)
                        | other -> other)

                "kind-swap", rendered swapped
            | 3 -> "drop-row", rendered (atoms |> List.removeAt (random.Next atoms.Length))
            | 4 -> "add-row", rendered (atoms @ [ atom random ])
            | 5 ->
                let position, chosen = at atoms
                let moved = place random

                let changed =
                    match chosen with
                    | SharedBorrow(_, sources) -> SharedBorrow(moved, sources)
                    | ExclusiveBorrow(_, sources) -> ExclusiveBorrow(moved, sources)
                    | BackedBy(_, sources) -> BackedBy(moved, sources)
                    | InvalidatedBy(_, event) -> InvalidatedBy(moved, event)
                    | other -> other

                "move-place", rendered (replaceAt position changed atoms)
            | 6 -> "drawn", (draw random).Bytes
            | _ ->
                let damaged = Array.copy genuine
                let offset = random.Next damaged.Length
                damaged[offset] <- damaged[offset] ^^^ byte (1 <<< random.Next 8)
                "section-flip", damaged

        { Family = family
          Relation = relation
          Bytes = bytes }

    /// Whether the violating consumer (it reads `right` while the result of
    /// `Pick(change left, change right)` is live) must still be refused under `variant`: when
    /// the variant replaces another section and leaves Pick's contract genuine, or keeps an
    /// exclusive result fact whose sources name parameter 1 (`right`) as the genuine contract does.
    let violationMustBeRefused (image: byte array) (variant: Variant) =
        let genuine =
            archiveSections image |> List.find (fst >> (=) variant.Relation) |> snd

        let exclusiveSources atoms =
            atoms
            |> List.collect (function
                | ExclusiveBorrow(target, sources) when target.Root = ResultRoot -> sources
                | _ -> [])

        match ProjectionCodec.decodeRelation genuine with
        | Error _ -> true
        | Ok descriptor ->
            let genuineRight =
                exclusiveSources (RelationDescriptor.relations descriptor)
                |> List.filter (fun source -> source.Root = ParameterRoot 1)

            if genuineRight.IsEmpty then
                // The variant replaced PickView's shared contract; Pick's stays genuine.
                true
            else
                match ProjectionCodec.decodeRelation variant.Bytes with
                | Error _ -> true
                | Ok mutated ->
                    exclusiveSources (RelationDescriptor.relations mutated)
                    |> List.exists (fun source ->
                        source.Root = ParameterRoot 1
                        && (source.Path.IsEmpty || List.contains source genuineRight))

    // ---- The FN2 / CRS1 exchange twin (FUZZ rows L1 and L3) ----
    //
    // `Stated(change slot: MutView[Span[u8]], next: Span[u8])` publishes
    // `prior_backed_by(result, slot)` (FN2) and `backed_by(slot, next)`: its result is the old
    // payload, backed by what `slot` held at entry. The consumer keeps `first` (the old payload's
    // source) loaned while `old` lives and writes `second` (the incoming source): 42. The violation
    // writes `first` while `old` is live (SEM202). The re-sealed exchange variants retarget the
    // prior payload (a Look input, a path, a non-result target), drop it, and forge Change-source
    // `backed_by` rows over the one Change input (a write token, so CRS1 refuses it as a source,
    // as itself and through a path); an admitted variant must still hold every oracle.

    let private exchangeProgram (write: string) =
        "module Main; import Exchange.Api.{Stated}; export func Main(): i32 { var first: [u8; 1] = [42]; var second: [u8; 1] = [7]; var holders: [Span[u8]; 1] = [first.AsSpan()]; var slot = match holders.GetMutChecked(0) { .Some(item) => item, .None => panic, }; let old = Stated(change slot, second.AsSpan()); "
        + write
        + " return i32.From(old[0]); }"

    let exchangeTwinWith (request: BuildRequest option) =
        twinOf
            "exchange"
            "api"
            true
            "module Exchange.Api; export func Stated(change slot: MutView[Span[u8]], next: Span[u8]): Span[u8] [prior_backed_by(result, slot), backed_by(slot, next)] { return slot.Replace(next); }"
            (exchangeProgram "second[0] = 1;")
            (exchangeProgram "first[0] = 1;")
            request

    let private priorOfSlot =
        PriorBackedBy({ Root = ResultRoot; Path = [] }, { Root = ParameterRoot 0; Path = [] })

    let private relationAtoms (bytes: byte array) =
        match ProjectionCodec.decodeRelation bytes with
        | Ok descriptor -> Some(RelationDescriptor.relations descriptor)
        | Error _ -> None

    /// Exchange variant `index` of a run seeded `seed`: half the variants are the targeted FN2/CRS1
    /// families over the section that carries `prior_backed_by(result, slot)`, the other half the
    /// general families of `variant`.
    let exchangeVariant (image: byte array) seed index =
        let random = FuzzCore.caseRandom seed index

        let stated =
            relationSections image
            |> List.tryFind (fun name ->
                archiveSections image
                |> List.find (fst >> (=) name)
                |> snd
                |> relationAtoms
                |> Option.exists (List.contains priorOfSlot))

        match stated with
        | Some relation when random.Next 2 = 0 ->
            let genuine = archiveSections image |> List.find (fst >> (=) relation) |> snd
            let atoms = (relationAtoms genuine).Value
            let slot = { Root = ParameterRoot 0; Path = [] }
            let next = { Root = ParameterRoot 1; Path = [] }
            let result = { Root = ResultRoot; Path = [] }
            let others = atoms |> List.filter ((<>) priorOfSlot)

            let family, atoms =
                match random.Next 7 with
                | 0 -> "prior-look-source", PriorBackedBy(result, next) :: others
                | 1 -> "prior-path-source", PriorBackedBy(result, { slot with Path = [ "S" ] }) :: others
                | 2 -> "prior-non-result-target", PriorBackedBy(next, slot) :: others
                | 3 -> "prior-drop", others
                | 4 -> "result-backed-by-token", atoms @ [ BackedBy(result, [ slot ]) ]
                | 5 -> "crs1-target-itself", atoms @ [ BackedBy(slot, [ slot ]) ]
                | _ -> "crs1-token-path-source", atoms @ [ BackedBy(slot, [ { slot with Path = [ "S" ] } ]) ]

            { Family = family
              Relation = relation
              Bytes = atoms |> List.map RelationAtom.render |> canonical |> frame }
        | _ -> variant image seed index

    /// Whether the exchange violation (writing `first` while the old payload is live) must stay
    /// refused under `variant`: when the variant replaces another section, or keeps
    /// `prior_backed_by(result, slot)`, the fact that loans `first` to the result.
    let exchangeViolationMustBeRefused (image: byte array) (variant: Variant) =
        let genuine =
            archiveSections image |> List.find (fst >> (=) variant.Relation) |> snd

        match relationAtoms genuine with
        | Some atoms when List.contains priorOfSlot atoms ->
            match relationAtoms variant.Bytes with
            | None -> true
            | Some mutated -> List.contains priorOfSlot mutated
        | _ -> true

    // ---- The Reclaimed twin (FUZZ row L2, the declarations section; BORROW-CLOSEOUT-002 C10) ----
    //
    // `Keep(v: i32, take h: Holder): i32 fails A` takes a must_drop owner and ends it in a local
    // before its fallible call, so its declaration publishes a failure disposition for parameter 1.
    // The re-sealed declaration variants forge that row: Reclaimed of the owner's own type (a
    // must_drop owner carries a cleanup obligation, so MIR refuses it, MIR057), Reclaimed of another
    // type, Returned (the caller would still own it), a dropped row, a row moved to the non-Take
    // parameter and a duplicated row. An admitted variant must hold every oracle (both consumers run
    // 42 cleanly); the violation, a use of the owner after it was taken, stays refused under any
    // contract.

    let private reclaimProgram (tail: string) =
        "module Main; import Holds.Hold.{Make, Keep}; export func Main(): i32 { use h = Make(40); let r = Keep(2, take h) catch { _ => 0, }; "
        + tail
        + " }"

    let reclaimTwinWith (request: BuildRequest option) =
        twinOf
            "holds"
            "hold"
            false
            "module Holds.Hold; export enum A { X } @must_drop export struct Holder { V: i32; @cleanup func Close(take self) { return; } } export func Make(v: i32): Holder { return Holder { V: v }; } func FA(v: i32): i32 fails A { if v == 1 { fail A.X; } return v; } export func Keep(v: i32, take h: Holder): i32 fails A { use kept = take h; return try FA(v); }"
            (reclaimProgram "return r + 40;")
            (reclaimProgram "return r + h.V;")
            request

    let private keepDeclaration (declarations: DeclarationContract list) =
        declarations
        |> List.tryPick (fun declaration ->
            match declaration.Shape with
            | FunctionDeclaration function' when declaration.Name = "Keep" -> Some(declaration, function')
            | _ -> None)

    /// Reclaimed variant `index` of a run seeded `seed`: a forged failure disposition of Keep in the
    /// declarations section (the library publishes no relation section, so no relation family).
    let reclaimVariant (image: byte array) seed index =
        let random = FuzzCore.caseRandom seed index

        let declarations =
            archiveSections image
            |> List.find (fst >> (=) "declarations")
            |> snd
            |> ProjectionCodec.decodeDeclarations

        match declarations with
        | Ok declarations ->
            let keep, function' =
                match keepDeclaration declarations with
                | Some found -> found
                | None -> failwith "the Reclaimed twin publishes no Keep declaration"

            let owner = function'.Parameters[1].TypeKey

            let other =
                declarations
                |> List.tryPick (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration _ when declaration.Name = "A" -> Some declaration.DeclarationKey
                    | _ -> None)
                |> Option.defaultValue function'.Parameters[0].TypeKey

            let genuine =
                function'.TakeFailureDispositions
                |> List.tryFind (fst >> (=) 1)
                |> Option.map snd
                |> Option.defaultValue []

            let family, dispositions =
                match random.Next 6 with
                | 0 -> "reclaimed-own-mustdrop", [ 1, [ ReclaimedContract owner ] ]
                | 1 -> "reclaimed-other-type", [ 1, [ ReclaimedContract other ] ]
                | 2 -> "returned-forged", [ 1, [ ReturnedContract ] ]
                | 3 -> "disposition-drop", []
                | 4 -> "disposition-moved-to-look", [ 0, genuine ]
                | _ -> "reclaimed-added", [ 1, genuine @ [ ReclaimedContract owner ] ]

            let forged =
                { keep with
                    Shape =
                        FunctionDeclaration
                            { function' with
                                TakeFailureDispositions = dispositions } }

            { Family = family
              Relation = "declarations"
              Bytes =
                declarations
                |> List.map (fun declaration -> if declaration = keep then forged else declaration)
                |> ProjectionCodec.encodeDeclarations }
        | Error problem -> failwithf "the genuine declarations section is refused: %A" problem

    /// The diagnostic code a refusal names (BKI*, SEM*, MIR*, ...), if any.
    let refusalCode (failure: 'failure) =
        let found =
            RegularExpressions.Regex.Match(sprintf "%A" failure, @"\b[A-Z]{3}[0-9]{3}\b")

        if found.Success then Some found.Value else None
