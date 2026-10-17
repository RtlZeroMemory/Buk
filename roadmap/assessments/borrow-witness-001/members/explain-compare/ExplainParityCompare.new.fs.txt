// What this file is:
// A one-off comparison harness of EXPLAIN-BORROW-QUERY-001 ruling BP-R128 (not committed).
// What it does:
// For every t3-7 and t4-11d parity case writes key, admission hash, rejected and diagnostic codes.
// Why and how:
// Run once at the base (old producer) and once on the branch (new producer); the TSVs are compared.
namespace Buk.Tests

open System
open System.IO
open System.Security.Cryptography
open System.Text
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

module internal ExplainParityCompare =
    let hash (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    let codes (source: SourceText) (body: MirBody<SemanticGenericState>) : string list =
        Pipeline.semanticGenericRejectionsWithWork Production (MirWork.unmetered ignore ignore) body
        |> List.collect (function
            | SourceViolation violation ->
                MirSourceDiagnostics.violationDiagnostics source (Pipeline.locateSourceViolation body violation)
                |> List.map _.Id
            | InvariantViolation _ -> [ "INVARIANT" ])

    let onLargeStack (work: unit -> 'T) =
        let mutable result = None
        let thread = Thread((fun () -> result <- Some(try Ok(work ()) with error -> Error error)), 256 * 1024 * 1024)
        thread.Start()
        thread.Join()

        match result with
        | Some(Ok value) -> value
        | Some(Error error) -> raise error
        | None -> failwith "no result"

    let line key admission (codes: string list) =
        $"{key}\t{hash admission}\t{not codes.IsEmpty}\t{String.Join(',', codes)}"

    let corpusLine (path: string) =
        PrimitiveParity.caseSession "explain-compare" path (fun session ->
            let admission =
                match session.InstantiatedMir() with
                | Ok _ -> "ok"
                | Error problems -> sprintf "%A" problems

            let result =
                match session.MirGeneric() with
                | Ok body -> codes (PackageSources.text session.Snapshot.Sources) body
                | Error problems -> [ sprintf "GENERIC-FAILED %A" problems |> hash ]

            line path admission result)

    let generatedLine (key: string) (source: string) =
        onLargeStack (fun () ->
            let bound = Helpers.bind source |> Helpers.get
            let builtins = Helpers.builtins bound.Module.Context

            let lowered =
                Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

            let admission =
                match Pipeline.instantiate lowered with
                | Ok _ -> "ok"
                | Error problems -> sprintf "%A" problems

            line key admission (codes (Helpers.source source) lowered))

type ExplainParityCompareTests() =
    [<Fact; Trait("Category", "ExplainParityCompare")>]
    member _.``write the comparison``() =
        let out = Environment.GetEnvironmentVariable "BUK_EXPLAIN_COMPARE_OUT"

        let t37 =
            PrimitiveParity.golden "t3-7"
            |> Map.keys
            |> Seq.filter (fun key -> not (key.StartsWith(DenseParity.relationPrefix, StringComparison.Ordinal)))
            |> Seq.map (fun key -> "t3-7\t" + ExplainParityCompare.corpusLine key)
            |> Seq.toList

        let pathology =
            PathologyParity.corpusCases ()
            |> List.map (fun key -> "t4-11d\t" + ExplainParityCompare.corpusLine key)

        let generated =
            PathologyParity.generated
            |> List.map (fun (key, source) -> "t4-11d\t" + ExplainParityCompare.generatedLine key source)

        File.WriteAllLines(out, t37 @ pathology @ generated)
