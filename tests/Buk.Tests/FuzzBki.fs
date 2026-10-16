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
        match random.Next 10 with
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

          for kind, place, sources in sourced do
              if kind = "exclusive" then
                  for otherKind, other, otherSources in sourced do
                      if overlaps place other then
                          if otherKind = "shared" then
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

    /// A real library with an any-source exclusive result and a shared view, built from source;
    /// its source-free consumer admits and runs 42, and a consumer that reads a listed source while
    /// the result is live is rejected (SEM202). Returns the library's .bki and a compiler of
    /// source-free consumers against it.
    let genuineTwin () =
        let consumer =
            "module Main; import Picks.Pick.{Buffer, Make, Pick, PickView}; export func Main(): i32 { var left = Make(1); var right = Make(2); let first = Pick(change left, change right, true); let firstCount = i32.Truncate(first.Count()); left.Set(10); right.Set(20); let seen = PickView(left, right, true); let seenCount = i32.Truncate(seen.Count()); return i32.From(left.First()) + i32.From(right.First()) + firstCount + seenCount + 4; }"

        let violation =
            "module Main; import Picks.Pick.{Make, Pick}; export func Main(): i32 { var left = Make(1); var right = Make(2); let picked = Pick(change left, change right, true); let peek = right.First(); if picked.Count() == 4 { return 42; } return i32.From(peek); }"

        let root = Helpers.tempSourcePackage consumer
        let library = Path.Combine(root, "picks")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        let librarySource = Path.Combine(library, "src", "pick.buk")

        File.WriteAllText(
            librarySource,
            "module Picks.Pick; export struct Buffer { Bytes: [u8; 4]; export func First(self): u8 { return self.Bytes[0]; } export func Set(change self, value: u8) { self.Bytes[0] = value; } } export func Make(seed: u8): Buffer { return Buffer { Bytes: [seed; 4] }; } export func Pick(change left: Buffer, change right: Buffer, first: bool): MutableSpan[u8] { if first { return left.Bytes.AsMutableSpan(); } return right.Bytes.AsMutableSpan(); } export func PickView(left: Buffer, right: Buffer, first: bool): Span[u8] [relation result = .SharedFrom(left, right)] { if first { return left.Bytes.AsSpan(); } return right.Bytes.AsSpan(); }"
        )

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"picks\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let manifest = Path.Combine(root, "buk.toml")
        File.AppendAllText(manifest, "\n[dependencies]\npicks = { path = \"picks\" }\n")
        let output = Path.Combine(root, "out")
        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        File.Delete librarySource
        File.Delete(Path.Combine(root, "src", "main.buk"))
        let bki = Path.Combine(output, "picks.bki")

        let compile (bkiPath: string) (source: string) =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                (Encoding.UTF8.GetBytes source)
                [ StableKey.create "picks" |> Helpers.get, bkiPath, true ]

        {| Root = root
           Artifact = artifact
           Bki = bki
           Consumer = consumer
           Violation = violation
           Compile = compile |}
