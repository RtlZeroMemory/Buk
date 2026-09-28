// What this file is:
// The BA3 architecture gates of the borrow fact producers (BORROW-OWNERS-007): exhaustive IR
// matches and the function-size ceiling.
// What it does:
// Scans the producer sources for catch-all match arms (`| _ ->`, `| _ when … ->`, `| _, _ ->`)
// whose sibling arms name a constructor of a guarded IR union, and measures every function's
// span against the 150-line (top level) and 60-line (nested) review thresholds.
// Why and how:
// A catch-all over an IR form silently answers "no loan", "no access" or "no fact" for every
// form added later (BA3). The canonical traversals (MirValue.children, MirInstruction.values,
// MirTerminator.values/successors) and the total classifiers (BorrowForms) are exhaustive, and
// producers reuse them. Each rule keeps an exact ratchet allowlist of today's remaining sites,
// each with its reason: a new site fails the test, and a listed site that is gone fails it too
// until its entry is removed, so the lists can only shrink. The Borrow* modules and MirBorrow
// have no oversized function (empty list). The catch-all lists in FactProducerGateAllowlist.fs
// (core borrow producers, other producers) name what the follow-up still has to make explicit.
namespace Buk.Tests

open System
open System.IO
open System.Text.RegularExpressions
open Xunit

module internal FactProducerScan =
    // The guarded unions: IR value, instruction, terminator, operator, cleanup, statement and
    // expression forms of MIR, the bound tree and HIR, and the BorrowForms classifier results.
    let guardedTypes =
        [ "src/Buk.Mir/MirModel.fs", "MirValueKind"
          "src/Buk.Mir/MirModel.fs", "MirInstruction"
          "src/Buk.Mir/MirModel.fs", "MirTerminator"
          "src/Buk.Mir/MirModel.fs", "MirUnaryOperator"
          "src/Buk.Mir/MirModel.fs", "MirBinaryOperator"
          "src/Buk.Mir/MirModel.fs", "MirCleanupAction"
          "src/Buk.Mir/BorrowForms.fs", "ValueCall"
          "src/Buk.Mir/BorrowForms.fs", "ValuePassing"
          "src/Buk.Semantics/SemanticModel.fs", "BoundExpressionKind"
          "src/Buk.Semantics/SemanticModel.fs", "BoundStatement"
          "src/Buk.Semantics/SemanticModel.fs", "BoundUnaryOperator"
          "src/Buk.Semantics/SemanticModel.fs", "BoundBinaryOperator"
          "src/Buk.Semantics/Hir/HirModel.fs", "HirExpressionKind"
          "src/Buk.Semantics/Hir/HirModel.fs", "HirStatement"
          "src/Buk.Semantics/Hir/HirModel.fs", "HirUnaryOperator"
          "src/Buk.Semantics/Hir/HirModel.fs", "HirBinaryOperator" ]

    let private indentation (line: string) = line.Length - line.TrimStart().Length

    // The constructors of one union declared as `type Name =` or `and Name =`, one case per line.
    let constructors (lines: string array) (name: string) =
        let header = Regex($@"^(type|and)\s+(internal\s+)?{name}\s*=")
        let case = Regex(@"^\s{4}\|\s*([A-Z]\w*)")

        match lines |> Array.tryFindIndex header.IsMatch with
        | None -> Set.empty
        | Some start ->
            lines
            |> Seq.skip (start + 1)
            |> Seq.takeWhile (fun line -> line = "" || Char.IsWhiteSpace line[0] || line.StartsWith "//")
            |> Seq.choose (fun line ->
                let found = case.Match line
                if found.Success then Some found.Groups[1].Value else None)
            |> Set.ofSeq

    let private catchAll = Regex(@"^(\s*)\|\s*_(?:\s*,\s*_)*\s*(when\b.*?)?->")
    let private identifier = Regex(@"\b[A-Z]\w*")

    let definition =
        Regex(@"^(\s*)(let|and|member)\s+(rec\s+)?(inline\s+)?(private\s+|internal\s+)?([\w.']+)")

    let private enclosing (lines: string array) (index: int) (depth: int) =
        seq { index - 1 .. -1 .. 0 }
        |> Seq.tryPick (fun at ->
            let found = definition.Match lines[at]

            if found.Success && found.Groups[1].Length < depth then
                Some found.Groups[6].Value
            else
                None)
        |> Option.defaultValue ""

    // The capitalized identifiers of the arms before a catch-all at the same indentation, up to
    // the match header (the first shallower line, or a same-indentation line that is no arm).
    let private siblingIdentifiers (lines: string array) (index: int) (depth: int) =
        let rec collect at found =
            if at < 0 then
                found
            else
                let text = lines[at].Trim()

                if text = "" || text.StartsWith "//" then
                    collect (at - 1) found
                else
                    let level = indentation lines[at]

                    let names (source: string) =
                        identifier.Matches source |> Seq.map _.Value |> Set.ofSeq

                    if level < depth || (level = depth && not (text.StartsWith "|")) then
                        Set.union found (names text)
                    elif level = depth then
                        collect (at - 1) (Set.union found (names (text.Split("->")[0])))
                    else
                        collect (at - 1) found

        collect (index - 1) Set.empty

    /// Every catch-all arm over a guarded union in the source lines: (line number, function).
    let catchAlls (guarded: Set<string>) (lines: string array) =
        lines
        |> Array.indexed
        |> Array.choose (fun (index, line) ->
            let found = catchAll.Match line

            if not found.Success then
                None
            else
                let depth = found.Groups[1].Length
                let siblings = siblingIdentifiers lines index depth

                if Set.intersect siblings guarded |> Set.isEmpty then
                    None
                else
                    Some(index + 1, enclosing lines index depth))
        |> Array.toList

    /// Every function whose span (nested functions, comments and closing brackets included)
    /// exceeds 150 lines at the file's top definition level or 60 lines when nested:
    /// (function, line, length, limit).
    let oversized (lines: string array) =
        let definitions =
            lines
            |> Array.indexed
            |> Array.choose (fun (index, line) ->
                let found = definition.Match line

                if found.Success then
                    Some(index, found.Groups[1].Length, found.Groups[6].Value)
                else
                    None)

        let top =
            if definitions.Length = 0 then
                0
            else
                definitions |> Array.map (fun (_, depth, _) -> depth) |> Array.min

        let spanEnd index depth =
            let closes (text: string) =
                text.StartsWith "|"
                || text.StartsWith ")"
                || text.StartsWith "]"
                || text.StartsWith "}"

            seq { index + 1 .. lines.Length - 1 }
            |> Seq.filter (fun at ->
                let text = lines[at].Trim()
                text <> "" && not (text.StartsWith "//"))
            |> Seq.takeWhile (fun at -> indentation lines[at] > depth || closes (lines[at].Trim()))
            |> Seq.fold (fun _ at -> at) index

        definitions
        |> Array.choose (fun (index, depth, name) ->
            let length = spanEnd index depth - index + 1
            let limit = if depth = top then 150 else 60

            if length > limit then
                Some(name, index + 1, length, limit)
            else
                None)
        |> Array.toList

[<Trait("Slice", "semantics")>]
[<Trait("Category", "ArchitectureGate")>]
type FactProducerGateTests() =
    static let repository = Helpers.repositoryRoot AppContext.BaseDirectory

    static let read (relative: string) =
        File.ReadAllLines(Path.Combine(repository, relative))

    static let guarded =
        FactProducerScan.guardedTypes
        |> List.map (fun (file, name) -> FactProducerScan.constructors (read file) name)
        |> Set.unionMany

    static let relativeFiles (directory: string) (pattern: string) =
        Directory.EnumerateFiles(Path.Combine(repository, directory), pattern)
        |> Seq.map (fun path -> Path.GetRelativePath(repository, path).Replace('\\', '/'))
        |> Seq.sort
        |> Seq.toList

    // The core borrow fact producers.
    static let coreProducers =
        relativeFiles "src/Buk.Mir" "Borrow*.fs"
        @ [ "src/Buk.Mir/MirBorrow.fs"
            "src/Buk.Mir/MirRelationInference.fs"
            "src/Buk.Mir/MirSummaryScheduler.fs"
            "src/Buk.Base/ArgumentAuthority.fs"
            "src/Buk.Base/TokenReach.fs" ]

    // The remaining fact producers and the canonical traversals.
    static let otherProducers =
        [ "src/Buk.Mir/MirModel.fs"
          "src/Buk.Mir/MirFacts.fs"
          "src/Buk.Mir/MirFlowVerification.fs"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs"
          "src/Buk.Semantics/Binding/BoundFlow.fs"
          "src/Buk.Semantics/Binding/BodyBinding.fs"
          "src/Buk.Semantics/Binding/ClosureBinding.fs"
          "src/Buk.Semantics/Binding/ArgumentBinding.fs"
          "src/Buk.Semantics/Hir/HirModel.fs"
          "src/Buk.Semantics/Hir/HirRelations.fs"
          "src/Buk.Semantics/Hir/HirOwnershipVerification.fs"
          "src/Buk.Semantics/Hir/HirBorrowedFacts.fs" ]

    // Compares observed counts per (file, function) with an exact allowlist.
    static let ratchet (rule: string) (observed: ((string * string) * int) list) allowed =
        let observed = Map.ofList observed

        let allowed =
            allowed
            |> List.map (fun (file, name, count, (_reason: string)) -> (file, name), count)
            |> Map.ofList

        let problems =
            Seq.append observed.Keys allowed.Keys
            |> Seq.distinct
            |> Seq.sort
            |> Seq.choose (fun ((file, name) as key) ->
                match Map.tryFind key observed, Map.tryFind key allowed with
                | Some count, Some limit when count = limit -> None
                | Some count, Some limit when count > limit ->
                    Some $"{file} {name}: {count} sites, allowlist {limit} (new site)"
                | Some count, Some limit -> Some $"{file} {name}: {count} sites, allowlist {limit} (shrink the entry)"
                | Some count, None -> Some $"{file} {name}: {count} sites, not allowlisted"
                | None, Some limit -> Some $"{file} {name}: no sites, allowlist {limit} (remove the entry)"
                | None, None -> None)
            |> Seq.toList

        Assert.True(problems.IsEmpty, rule + ":\n" + String.Join("\n", problems))

    static let catchAllCounts files =
        files
        |> List.collect (fun file ->
            FactProducerScan.catchAlls guarded (read file)
            |> List.countBy snd
            |> List.map (fun (name, count) -> (file, name), count))

    // Today's catch-alls outside the core producers, per function, each with the reason its
    // answer is closed or conservative. The follow-up that makes them explicit empties this list.
    static let catchAllAllowlist: (string * string * int * string) list =
        FactProducerGateAllowlist.catchAlls

    // Today's oversized functions outside the core borrow modules.
    static let sizeAllowlist: (string * string * int * string) list =
        FactProducerGateAllowlist.sizes

    [<Fact>]
    member _.``the scanner reads the guarded unions``() =
        for name in
            [ "MirStructuredCallbackScope"
              "ScopeCall"
              "NoPassingForm"
              "MirStoreLocal"
              "MirReturn"
              "BoundCall"
              "HirCall" ] do
            Assert.Contains(name, guarded)

    [<Fact>]
    member _.``the scanner finds catch-alls over guarded unions and nothing else``() =
        let scan (source: string) =
            FactProducerScan.catchAlls guarded (source.Replace("\r", "").Split '\n')

        let overValue =
            "    let f value =\n        match value.Kind with\n        | MirLoadLocal local -> Some local\n        | _ -> None"

        let overOption =
            "    let f value =\n        match value with\n        | Some local -> Some local\n        | _ -> None"

        let overTuple =
            "    let f left right =\n        match left, right with\n        | MirReturn _, MirPanic -> true\n        | _, _ -> false"

        let guardedWhen =
            "    let f value =\n        match value with\n        | MirGoto target -> [ target ]\n        | _ when true -> []"

        let explicitArms =
            "    let f value =\n        match value with\n        | MirGoto target -> [ target ]\n        // no successor\n        | MirPanic -> []"

        Assert.Equal<(int * string) list>([ 4, "f" ], scan overValue)
        Assert.Empty(scan overOption)
        Assert.Equal<(int * string) list>([ 4, "f" ], scan overTuple)
        Assert.Equal<(int * string) list>([ 4, "f" ], scan guardedWhen)
        Assert.Empty(scan explicitArms)

    [<Fact>]
    member _.``the size scanner measures nested and top-level spans``() =
        let body count =
            List.replicate count "        x ()" |> String.concat "\n"

        let nested = $"let top () =\n    let inner () =\n{body 61}\n    inner ()"
        let lines = nested.Split '\n'
        Assert.Equal<(string * int * int * int) list>([ "inner", 2, 62, 60 ], FactProducerScan.oversized lines)
        let fits = $"let top () =\n    let inner () =\n{body 58}\n    inner ()"
        Assert.Empty(FactProducerScan.oversized (fits.Split '\n'))

    [<Fact>]
    member _.``the core borrow producers keep only their allowlisted catch-alls``() =
        ratchet
            "catch-alls over IR forms in the core borrow producers"
            (catchAllCounts coreProducers)
            FactProducerGateAllowlist.coreCatchAlls

    [<Fact>]
    member _.``the other fact producers keep only their allowlisted catch-alls``() =
        ratchet "catch-alls over IR forms in the other fact producers" (catchAllCounts otherProducers) catchAllAllowlist

    [<Fact>]
    member _.``borrow functions stay within the size ceiling``() =
        let observed files =
            files
            |> List.collect (fun file ->
                FactProducerScan.oversized (read file)
                |> List.map (fun (name, _, _, _) -> file, name))
            |> List.countBy id

        let borrowModules =
            relativeFiles "src/Buk.Mir" "Borrow*.fs" @ [ "src/Buk.Mir/MirBorrow.fs" ]

        ratchet "functions over 150/60 lines in the borrow modules" (observed borrowModules) []

        let others =
            [ "src/Buk.Mir/MirRelationInference.fs"
              "src/Buk.Mir/MirSummaryScheduler.fs"
              "src/Buk.Mir/MirFlowVerification.fs"
              "src/Buk.Mir/MirFacts.fs"
              "src/Buk.Semantics/Binding/FunctionSummaries.fs"
              "src/Buk.Semantics/Binding/BoundFlow.fs"
              "src/Buk.Semantics/Hir/HirRelations.fs"
              "src/Buk.Semantics/Hir/HirOwnershipVerification.fs" ]

        ratchet "functions over 150/60 lines in the other fact producers" (observed others) sizeAllowlist
