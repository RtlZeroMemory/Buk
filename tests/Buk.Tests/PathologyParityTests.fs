// What this file is:
// The pinned parity test of PERF-IDENTITY-001 T4.11(d) (the reaching walk shared across exits
// and the memoized transient argument facts). `PathologyParityTests` is one xUnit collection of
// the MIR domain.
// What it does:
// Hashes what the changed analyses decide for three kinds of case: corpus cases whose expected
// diagnostic is an argument conflict (SEM125) or an escape (SEM351), and run cases of the borrow
// directories (DenseParity.caseHash: the Instantiated admission's result and the SemanticGeneric
// borrow conflicts with their charged work); generated chained and chained generic bodies (the
// pathology shapes of tools/compile-scale.ps1 at small counts: many panic exits, repeated
// cleanup calls); and a generic body whose operand snapshot is forged into the shapes the
// cyclic-temporary rule rejects. The test iterates the golden's own keys
// (tests/fixtures/perf-parity/t4-11d.json, `{ case: sha256 }`).
// Why and how:
// T4.11(d) changes how often two borrow walks run, never what they decide: every first
// problem, witness, diagnostic text and work charge must equal the parent commit's.
// BUK_PERF_PARITY_CAPTURE=1 rewrites the golden from a fresh selection; it was captured at the
// sprint base 68061041 (the parent of T4.11(d)). BUK_PARITY_RENDER=<directory> also writes each
// row's hashed text there (ParityRender, BP-R258; corpus rows through DenseParity.caseHash).
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

module internal PathologyParity =
    let goldenPath () = PrimitiveParity.goldenFile "t4-11d"

    let private hash (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    let private header (path: string) =
        File.ReadLines path
        |> Seq.takeWhile (fun line -> line.TrimStart().StartsWith "//")
        |> Seq.toList

    /// Capture only: up to 40 evenly spaced cases per selection, in ordinal path order.
    let corpusCases () =
        let root = Corpus.directory ()

        let relative (path: string) =
            Path.GetRelativePath(root, path).Replace('\\', '/')

        let files kind pattern =
            Directory.GetDirectories(Path.Combine(root, kind), pattern)
            |> Seq.collect (fun directory -> Directory.GetFiles(directory, "*.buk", SearchOption.AllDirectories))
            |> Seq.filter (fun path ->
                header path
                |> List.exists (fun line -> line.TrimStart().StartsWith "// corpus:"))
            |> Seq.sortWith (fun left right -> String.CompareOrdinal(relative left, relative right))
            |> Seq.toArray

        let expecting (id: string) (paths: string array) =
            paths
            |> Array.filter (fun path ->
                header path
                |> List.exists (fun line -> line.Contains "expect-error:" && line.Contains id))

        let spaced (paths: string array) =
            if paths.Length <= 40 then
                List.ofArray paths
            else
                [ for index in 0..39 -> paths[index * paths.Length / 40] ]

        let failing = files "fail" "*"

        spaced (expecting "SEM125" failing)
        @ spaced (expecting "SEM351" failing)
        @ spaced (files "run" "borrow*")
        |> List.map relative
        |> List.distinct

    /// The chained generic shape of tools/compile-scale.ps1 (Get-ChainedGenericProgram).
    let chainedGeneric count =
        let builder = StringBuilder()

        builder.Append(
            "module Main;\n\ninterface Step { func Next(self, value: i32): i32; }\nstruct Counter { Limit: i32; }\n"
        )
        |> ignore

        builder.Append(
            "conform Counter to Step { func Next(self, value: i32): i32 { if value > self.Limit { panic; } return value + 1; } }\n"
        )
        |> ignore

        builder.Append(
            "@must_drop struct Res { Value: i32; @cleanup func Close(take self) { return; } }\nfunc Note(value: i32) { return; }\n\n"
        )
        |> ignore

        builder.Append(
            "func Run[T](s: T): i32 requires T: Step\n{\n    use r = Res { Value: 1 };\n    var a: [i32; 4] = [0; 4];\n    let v0: i32 = r.Value - 1;\n"
        )
        |> ignore

        for index in 1 .. count - 1 do
            let value =
                if index % 100 = 0 then
                    $"s.Next(v{index - 1})"
                else
                    $"v{index - 1} + 1"

            builder.Append($"    let v{index}: i32 = {value};\n") |> ignore

            if index % 250 = 0 then
                builder.Append($"    defer {{ Note(v{index}); }}\n") |> ignore

        let last = count - 1

        builder.Append(
            $"    a[1] = v{last};\n    let read: scoped func(): i32 = || a[1];\n    return read() - {last} + 42;\n}}\n\n"
        )
        |> ignore

        builder.Append("export func Main(): i32 { return Run(Counter { Limit: 1000000000 }); }\n")
        |> ignore

        builder.ToString()

    /// The chained shape of tools/compile-scale.ps1 (`v{i} = v{i-1} + 1`).
    let chained count =
        let statements =
            [ 1 .. count - 1 ]
            |> List.map (fun index -> $"    let v{index}: i32 = v{index - 1} + 1;\n")
            |> String.concat ""

        $"module Main;\n\nexport func Main(): i32\n{{\n    let v0: i32 = 0;\n{statements}    return v{count - 1} - {count - 1} + 42;\n}}\n"

    let generated =
        [ "generated/chained-generic-300", chainedGeneric 300
          "generated/chained-generic-600", chainedGeneric 600
          "generated/chained-600", chained 600 ]

    let private onLargeStack (work: unit -> 'T) : 'T =
        let mutable result = None

        let thread =
            Threading.Thread(
                (fun () ->
                    result <-
                        Some(
                            try
                                Ok(work ())
                            with error ->
                                Error error
                        )),
                256 * 1024 * 1024
            )

        thread.Start()
        thread.Join()

        match result with
        | Some(Ok value) -> value
        | Some(Error error) ->
            Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw()
            failwith "unreachable"
        | None -> failwith "the large-stack thread ended without a result"

    /// A generated source's Instantiated admission result and SemanticGeneric borrow conflicts
    /// with their charged work, as the text its hash covers.
    let generatedText (source: string) =
        onLargeStack (fun () ->
            let bound = Helpers.bind source |> Helpers.get
            let builtins = Helpers.builtins bound.Module.Context

            let lowered =
                Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

            let admission =
                match Pipeline.instantiate lowered with
                | Ok _ -> "ok"
                | Error problems -> sprintf "%A" problems

            let mutable work = 0L

            // The build's SemanticGeneric rejections (explain borrow's one producer, EXPLAIN-BORROW-QUERY-001).
            let conflicts =
                Pipeline.semanticGenericRejectionsWithWork
                    Production
                    (MirWork.unmetered (fun () -> work <- work + 1L) ignore)
                    lowered

            admission + "\n--\n" + sprintf "%A\nwork=%d" conflicts work)

    /// The generic operand snapshot of CheckedArithmeticSemanticTests forged into a cyclic
    /// temporary (0), a call (1) and a declaration (2): the admission's problem text.
    let forgedSnapshotText malformed =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let verified =
            Helpers.parse
                "module Main; func Observe[T](value: T, bytes: Span[u8]): Span[u8] requires T: Copy { return bytes; } func Poke[T](change value: T, bytes: Span[u8]): Span[u8] requires T: Copy { return bytes; } func Run[T](change value: T, bytes: Span[u8]): usize requires T: Copy { return Observe(value, Poke(change value, bytes)).Count() + Observe(value, Poke(change value, bytes)).Count(); } export func Main(): i32 { var a: [u8; 2] = [1; 2]; var n = 41; return i32.Truncate(Run(change n, a.AsSpan())) + 40; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forge (body: UncheckedMir) =
            { body with
                FunctionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Function =
                                { template.Function with
                                    Blocks =
                                        template.Function.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (fun instruction ->
                                                        match instruction with
                                                        | MirSnapshotLocal(local, value) when
                                                            template.Parameters
                                                            |> List.exists (fun parameter ->
                                                                parameter.TypeId = value.Type)
                                                            ->
                                                            match malformed with
                                                            | 0 ->
                                                                MirSnapshotLocal(
                                                                    local,
                                                                    { value with Kind = MirLoadLocal local }
                                                                )
                                                            | 1 ->
                                                                MirSnapshotLocal(
                                                                    local,
                                                                    { value with
                                                                        Kind =
                                                                            MirCall(template.Function.FunctionId, []) }
                                                                )
                                                            | _ -> MirDeclareLocal(local, false, value.Type)
                                                        | other -> other) }) } }) }

        match Pipeline.tryAdmitSemanticGenericUnchecked forge verified with
        | Ok _ -> "ok"
        | Error problem -> problem

    let forged = [ for malformed in 0..2 -> $"forged/snapshot-{malformed}", malformed ]

    /// One row's hash; a generated or forged row is also rendered under BUK_PARITY_RENDER (BP-R258).
    let caseHash (key: string) =
        let rendered text =
            let value = hash text
            ParityRender.write "t4-11d" key value text
            value

        match generated |> List.tryFind (fst >> (=) key), forged |> List.tryFind (fst >> (=) key) with
        | Some(_, source), _ -> rendered (generatedText source)
        | None, Some(_, malformed) -> rendered (forgedSnapshotText malformed)
        | None, None -> DenseParity.caseHash key

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type PathologyParityTests() =
    [<Fact>]
    member _.``borrow walk cases decide and charge as at the parent commit``() =
        if Environment.GetEnvironmentVariable "BUK_PERF_PARITY_CAPTURE" = "1" then
            // A re-capture keeps the pinned case set and order (BP-R128): only the hashes move.
            PrimitiveParity.golden "t4-11d"
            |> Map.keys
            |> Seq.map (fun key -> key, PathologyParity.caseHash key)
            |> Seq.toList
            |> PrimitiveParity.writeGolden "t4-11d" true

        // `#` keys are the file's notes (the FP1 #decided-delta, R90).
        let golden =
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(PathologyParity.goldenPath ()))
            |> Seq.filter (fun entry -> not (entry.Key.StartsWith '#'))
            |> Seq.map (fun entry -> KeyValuePair(entry.Key, entry.Value))
            |> Dictionary

        Assert.True(golden.Count > 100, $"the golden pins {golden.Count} cases")

        let differing =
            [ for entry in golden do
                  let hash =
                      if ParityRender.enabled () then
                          // BP-R258: render every row, also past a pinned file that no longer exists.
                          try
                              PathologyParity.caseHash entry.Key
                          with :? FileNotFoundException ->
                              ParityRender.missing "t4-11d" entry.Key
                              "missing"
                      else
                          PathologyParity.caseHash entry.Key

                  ParityRender.recapture "t4-11d" entry.Key hash

                  if hash <> entry.Value then
                      $"{entry.Key}: {hash} differs from golden {entry.Value}" ]

        Assert.True(differing.IsEmpty, String.concat "\n" differing)
