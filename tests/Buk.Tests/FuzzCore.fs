// What this file is:
// The shared driver of the borrow fuzz targets (BORROW-CORE-001 T2.14): run options, the
// seeded case loop with its case and time budgets, finding files and the run record.
// What it does:
// `options` reads one run's settings from the BUK_FUZZ_* variables that `buk.ps1 fuzz` sets
// (or takes the fixed in-suite settings). `run` draws case i from its own Random seeded by
// (seed, i), so every case is reproducible alone, checks it, shrinks a failing case, writes one
// finding file per failure and a `fuzz-run.json` record (`buk.fuzz-run.v1`), and returns the
// summary the caller asserts.
// Why and how:
// The targets differ only in how a case is drawn, checked and shrunk; the budgets, the
// reproducibility rule and the record format have this one owner. Time is a budget only:
// verdicts never depend on it, and a run stops at its case count or its seconds, whichever
// comes first. A control run names its control in the record so the harness can check that the
// control was detected within its detection budget.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text.Json

module internal FuzzCore =

    type Options =
        { Target: string
          Seed: int
          Cases: int
          Seconds: float
          Output: string option
          Control: string option
          // A control run stops at its first finding of one of these kinds (its detection).
          StopOn: string list }

    type Finding =
        { Case: int
          Kind: string
          Detail: string
          Witness: string }

    type Summary =
        { Options: Options
          Completed: int
          Findings: Finding list
          Elapsed: TimeSpan
          Coverage: Map<string, int> }

    /// The settings of a `buk.ps1 fuzz` run for `target`, when this process is one.
    let soakOptions target =
        match Environment.GetEnvironmentVariable "BUK_FUZZ_TARGET" with
        | value when value = target ->
            let number name fallback =
                match Environment.GetEnvironmentVariable name with
                | null
                | "" -> fallback
                | text -> Double.Parse(text, Globalization.CultureInfo.InvariantCulture)

            let text name =
                match Environment.GetEnvironmentVariable name with
                | null
                | "" -> None
                | value -> Some value

            let control = text "BUK_FUZZ_CONTROL"

            let stopOn =
                text "BUK_FUZZ_DETECT"
                |> Option.map (fun value -> value.Split(',', StringSplitOptions.RemoveEmptyEntries) |> List.ofArray)
                |> Option.defaultValue []

            Some
                { Target = target
                  Seed = int (number "BUK_FUZZ_SEED" 1.0)
                  Cases = int (number "BUK_FUZZ_CASES" 1000.0)
                  Seconds = number "BUK_FUZZ_SECONDS" 600.0
                  Output = text "BUK_FUZZ_OUTPUT"
                  Control = control
                  StopOn = stopOn }
        | _ -> None

    /// The fixed in-suite settings of a target.
    let suiteOptions target seed cases =
        { Target = target
          Seed = seed
          Cases = cases
          Seconds = 600.0
          Output = None
          Control = None
          StopOn = [] }

    /// The seed of case `index` of a run seeded `seed`: a SplitMix64 finalizer over both, so a
    /// case is the same in every process. (`HashCode.Combine` is randomized per process, so a
    /// production replay or a stored finding would not meet the same case.)
    let caseSeed (seed: int) (index: int) =
        let z0 =
            ((uint64 (uint32 seed) <<< 32) ||| uint64 (uint32 index)) + 0x9E3779B97F4A7C15UL

        let z1 = (z0 ^^^ (z0 >>> 30)) * 0xBF58476D1CE4E5B9UL
        let z2 = (z1 ^^^ (z1 >>> 27)) * 0x94D049BB133111EBUL
        int ((z2 ^^^ (z2 >>> 31)) &&& 0x7FFFFFFFUL)

    /// The Random of case `index` of a run seeded `seed` (a seeded Random is deterministic).
    let caseRandom seed index = Random(caseSeed seed index)

    let private writeJson (path: string) value =
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(value, JsonSerializerOptions(WriteIndented = true))
            + "\n"
        )

    /// Runs one target: `draw` makes a case from its Random, `check` returns its failure,
    /// `shrink` minimises a failing case under a predicate, `witness` prints a case and
    /// `cover` names the coverage cells a case touches.
    let run
        (options: Options)
        (draw: Random -> 'case)
        (check: 'case -> (string * string) option)
        (shrink: ('case -> bool) -> 'case -> 'case)
        (witness: 'case -> string)
        (cover: 'case -> string list)
        =
        let clock = Stopwatch.StartNew()
        let findings = ResizeArray<Finding>()

        let coverage =
            Collections.Generic.SortedDictionary<string, int>(StringComparer.Ordinal)

        let mutable completed = 0

        options.Output |> Option.iter (Directory.CreateDirectory >> ignore)

        while completed < options.Cases
              && clock.Elapsed.TotalSeconds < options.Seconds
              && not (
                  findings
                  |> Seq.exists (fun finding -> List.contains finding.Kind options.StopOn)
              ) do
            let index = completed
            let case = draw (caseRandom options.Seed index)

            for cell in cover case do
                coverage[cell] <-
                    (match coverage.TryGetValue cell with
                     | true, count -> count
                     | _ -> 0)
                    + 1

            match check case with
            | None -> ()
            | Some(kind, detail) ->
                let stillFails candidate =
                    match check candidate with
                    | Some(candidateKind, _) -> candidateKind = kind
                    | None -> false

                let small = shrink stillFails case

                let finalDetail =
                    match check small with
                    | Some(_, text) -> text
                    | None -> detail

                let finding =
                    { Case = index
                      Kind = kind
                      Detail = finalDetail
                      Witness = witness small }

                findings.Add finding

                options.Output
                |> Option.iter (fun directory ->
                    File.WriteAllText(
                        Path.Combine(directory, $"finding-{options.Target}-{options.Seed}-{index}.txt"),
                        $"target {options.Target}\nseed {options.Seed}\ncase {index}\nkind {kind}\ndetail {finalDetail}\n\n{finding.Witness}\n"
                    ))

            completed <- completed + 1

        let summary =
            { Options = options
              Completed = completed
              Findings = List.ofSeq findings
              Elapsed = clock.Elapsed
              Coverage = coverage |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq }

        options.Output
        |> Option.iter (fun directory ->
            writeJson
                (Path.Combine(directory, "fuzz-run.json"))
                {| schemaVersion = "buk.fuzz-run.v1"
                   target = options.Target
                   seed = options.Seed
                   casesBudget = options.Cases
                   secondsBudget = options.Seconds
                   control = options.Control |> Option.toObj
                   completed = completed
                   seconds = clock.Elapsed.TotalSeconds
                   findings =
                    [| for finding in findings ->
                           {| case = finding.Case
                              kind = finding.Kind
                              detail = finding.Detail |} |]
                   firstFinding =
                    (if findings.Count = 0 then
                         Nullable()
                     else
                         Nullable findings[0].Case)
                   coverage = summary.Coverage |})

        summary

    /// Greedy list shrinking: drop single elements while the predicate still holds.
    let shrinkList (keep: 'item list -> bool) (items: 'item list) =
        let mutable current = items
        let mutable index = 0

        while index < current.Length do
            let candidate = current |> List.removeAt index

            if keep candidate then
                current <- candidate
            else
                index <- index + 1

        current

    /// The message an assertion prints for a summary with findings.
    let describe (summary: Summary) =
        summary.Findings
        |> List.truncate 3
        |> List.map (fun finding -> $"case {finding.Case} {finding.Kind}: {finding.Detail}\n{finding.Witness}")
        |> String.concat "\n\n"
