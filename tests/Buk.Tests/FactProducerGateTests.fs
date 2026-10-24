// What this file is:
// The BA3 architecture gates of the borrow fact producers (BORROW-OWNERS-007): exhaustive IR
// matches and the function-size ceiling.
// What it does:
// Scans the producer sources for catch-all match arms whose sibling arms name a constructor of a
// guarded IR union: `_`, any lower-case or `_`-prefixed binding, tuples of those, with guards,
// aliases or parentheses, partial tuple wildcards (`MirGoto _, _`), and arms in the middle of a
// line (one-line matches, `function`). Keys each arm by the nesting path of its definitions
// (`outer/inner`, BORROW-FIX-G8A, RR-32), and measures every function's span against the
// 150-line (top level) and 60-line (nested) review thresholds.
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

    let private identifier = Regex(@"\b[A-Z]\w*")

    let private names (source: string) =
        identifier.Matches source |> Seq.map _.Value |> Set.ofSeq

    // The code of one line: character and string literals emptied, a trailing comment dropped.
    let code (line: string) =
        let literals =
            Regex.Replace(Regex.Replace(line, @"'(?:\\.|[^'\\])'", "' '"), "\"(?:\\\\.|[^\"\\\\])*\"", "\"\"")

        match literals.IndexOf "//" with
        | -1 -> literals
        | comment -> literals.Substring(0, comment)

    // An arm bar: not part of `||`, `|>`, `<|`, `[|`, `|]` or an active-pattern banana `(|`, `|)`.
    let private bar = Regex(@"(?<![|\[<(])\|(?![|\]>)])")

    /// The arms a line of code opens: (column of the bar, pattern before `->`). The pattern is
    /// read at the bar's own bracket depth: a segment that reaches another bar at that depth
    /// before its arrow is an or-pattern alternative (the last alternative carries the arm), a bar
    /// inside brackets (`MirPass(_, (Change | Look), …)`) opens no arm, and a pattern whose arrow
    /// is on a later line (a multi-line guard or pattern) runs to the end of the line. The first
    /// arm of a one-line match has no bar (headlessArm).
    let arms (text: string) =
        let bars = bar.Matches text |> Seq.map _.Index |> Set.ofSeq

        let armAt start =
            let rec walk index depth =
                if index >= text.Length then
                    Some(start, text.Substring(start + 1).Trim())
                else
                    match text[index] with
                    | '('
                    | '['
                    | '{' -> walk (index + 1) (depth + 1)
                    | ')'
                    | ']'
                    | '}' -> if depth = 0 then None else walk (index + 1) (depth - 1)
                    | '-' when depth = 0 && index + 1 < text.Length && text[index + 1] = '>' ->
                        Some(start, text.Substring(start + 1, index - start - 1).Trim())
                    | '|' when depth = 0 && bars.Contains index -> None
                    | _ -> walk (index + 1) depth

            walk (start + 1) 0

        bars |> Seq.choose armAt |> Seq.toList

    let private headless = Regex(@"\b(?:with|function)\s+([^|]*?)->")

    // The pattern of a one-line match's first arm, which has no bar: `match v with A x -> …`.
    let private headlessArm (text: string) =
        let found = headless.Match text

        if found.Success && found.Groups[1].Value.Trim() <> "" then
            [ found.Groups[1].Value.Trim() ]
        else
            []

    // Splits text at a separator outside brackets; None when the brackets do not balance.
    let private splitTop (separator: char) (text: string) =
        let rec walk index depth start parts =
            if depth < 0 then
                None
            elif index = String.length text then
                if depth = 0 then
                    Some(List.rev (text.Substring(start).Trim() :: parts))
                else
                    None
            else
                match text[index] with
                | '('
                | '['
                | '{' -> walk (index + 1) (depth + 1) start parts
                | ')'
                | ']'
                | '}' -> walk (index + 1) (depth - 1) start parts
                | character when character = separator && depth = 0 ->
                    walk (index + 1) depth (index + 1) (text.Substring(start, index - start).Trim() :: parts)
                | _ -> walk (index + 1) depth start parts

        walk 0 0 0 []

    let private guard = Regex(@"\s+when(\s.*)?$")
    let private alias = Regex(@"\s+as\s+_?[a-z_][\w']*$")
    let private bindingName = Regex(@"^_?[a-z_][\w']*$")

    // A pattern without its guard, its `as` alias and the parentheses around the whole of it.
    let rec private bare (pattern: string) =
        let text = alias.Replace(guard.Replace(pattern.Trim(), ""), "").Trim()

        let wrapped =
            text.StartsWith "("
            && text.EndsWith ")"
            && splitTop ',' (text.Substring(1, text.Length - 2)) |> Option.isSome

        if wrapped then
            bare (text.Substring(1, text.Length - 2))
        else
            text

    /// What an arm pattern catches: everything (`_`, a lower-case or `_`-prefixed binding, a tuple
    /// of those, with any guard, alias or parentheses), everything at some tuple positions
    /// (`MirGoto _, _`), or only named forms.
    type ArmShape =
        | Whole
        | Positions of int list
        | Specific

    let rec shape (pattern: string) =
        let text = bare pattern

        if bindingName.IsMatch text && text <> "true" && text <> "false" && text <> "null" then
            Whole
        else
            match splitTop ',' text with
            | Some parts when parts.Length > 1 ->
                let wild =
                    parts
                    |> List.indexed
                    |> List.filter (fun (_, part) -> shape part = Whole)
                    |> List.map fst

                if wild.Length = parts.Length then Whole
                elif wild.IsEmpty then Specific
                else Positions wild
            | _ -> Specific

    // The patterns of the arms before a catch-all, and the match header's text. Same-line arms
    // before the bar (and a headless first arm) come first; a line-start arm also collects the
    // arm lines at its indentation upward, up to the header (the first shallower line, or a
    // same-indentation line that is no arm).
    let private siblings (lines: string array) (index: int) (column: int) =
        let line = code lines[index]
        let before = line.Substring(0, column)

        let sameLine = (arms before |> List.map snd) @ headlessArm before

        let rec collect at patterns header =
            if at < 0 then
                patterns, header
            else
                let text = (code lines[at]).Trim()

                if text = "" then
                    collect (at - 1) patterns header
                else
                    let level = indentation lines[at]
                    let depth = indentation lines[index]

                    if level < depth || (level = depth && not (text.StartsWith "|")) then
                        patterns @ headlessArm text, text
                    elif level = depth then
                        collect (at - 1) (patterns @ (arms text |> List.map snd)) header
                    else
                        collect (at - 1) patterns header

        if line.Trim().StartsWith "|" then
            collect (index - 1) sameLine before
        else
            sameLine, before

    // Whether a catch-all of this shape stands for forms of a guarded union its siblings name:
    // anywhere in their patterns or the header for a whole catch-all, at the wildcard positions
    // of same-arity tuple siblings for a partial one.
    let private overGuarded (guarded: Set<string>) shape (patterns: string list, header: string) =
        let hits source =
            not (Set.intersect (names source) guarded).IsEmpty

        match shape with
        | Specific -> false
        | Whole -> hits header || List.exists hits patterns
        | Positions positions ->
            patterns
            |> List.exists (fun pattern ->
                match splitTop ',' (bare pattern) with
                | Some parts ->
                    positions
                    |> List.exists (fun position -> position < parts.Length && hits parts[position])
                | None -> false)

    let definition =
        Regex(
            @"^(\s*)(?:static\s+)?(?:let|and|member|override|default)\s+(?:(?:rec|inline|private|internal|public|mutable)\s+)*([\w.']+)"
        )

    // A code line: neither blank nor a line comment.
    let private significant (line: string) =
        let text = line.Trim()
        text <> "" && not (text.StartsWith "//")

    /// The nesting path of the definitions around every line (`outer/inner`), keyed by names,
    /// not line numbers, so an unrelated edit does not move it. A definition on the line itself
    /// encloses the line's mid-line arms. A definition encloses a later line only when no code
    /// line between them is as shallow as it (an earlier sibling binding has ended by then).
    /// One forward pass keeps the open definitions on a stack of strictly increasing
    /// indentation, so a file is indexed in time linear in its lines.
    let paths (lines: string array) =
        let enclosing = Collections.Generic.List<int * string>()

        lines
        |> Array.map (fun line ->
            let own = definition.Match line

            let depth =
                if own.Success then
                    own.Groups[1].Length
                else
                    indentation line

            let outer =
                enclosing
                |> Seq.takeWhile (fun (level, _) -> level < depth)
                |> Seq.map snd
                |> Seq.toList

            if significant line then
                while enclosing.Count > 0 && fst enclosing[enclosing.Count - 1] >= depth do
                    enclosing.RemoveAt(enclosing.Count - 1)

                if own.Success then
                    enclosing.Add((depth, own.Groups[2].Value))

            (if own.Success then
                 outer @ [ own.Groups[2].Value ]
             else
                 outer)
            |> String.concat "/")

    /// Every catch-all arm over a guarded union, at the start of a line or mid-line:
    /// (line number, nesting path).
    let catchAlls (guarded: Set<string>) (lines: string array) =
        let paths = paths lines

        lines
        |> Array.indexed
        |> Array.collect (fun (index, line) ->
            arms (code line)
            |> List.filter (fun (column, pattern) -> overGuarded guarded (shape pattern) (siblings lines index column))
            |> List.map (fun _ -> index + 1, paths[index])
            |> List.toArray)
        |> Array.toList

    /// Every function whose span (nested functions, comments and closing brackets included)
    /// exceeds 150 lines at the file's top definition level or 60 lines when nested:
    /// (nesting path, line, length, limit). A span ends at the last code line before the first
    /// later code line that is as shallow as its definition and starts with no closing bracket
    /// or arm; one forward pass over the stack of open definitions finds every end.
    let oversized (lines: string array) =
        let paths = paths lines

        let definitions =
            lines
            |> Array.indexed
            |> Array.choose (fun (index, line) ->
                let found = definition.Match line

                if found.Success then
                    Some(index, found.Groups[1].Length, paths[index])
                else
                    None)

        let top =
            if definitions.Length = 0 then
                0
            else
                definitions |> Array.map (fun (_, depth, _) -> depth) |> Array.min

        let closes (text: string) =
            text.StartsWith "|"
            || text.StartsWith ")"
            || text.StartsWith "]"
            || text.StartsWith "}"

        let ends = Array.create lines.Length -1
        let depths = Array.create lines.Length -1

        for index, depth, _ in definitions do
            depths[index] <- depth

        let opened = Collections.Generic.List<int * int>()
        let mutable last = -1

        lines
        |> Array.iteri (fun at line ->
            if significant line then
                if not (closes (line.Trim())) then
                    while opened.Count > 0 && snd opened[opened.Count - 1] >= indentation line do
                        ends[fst opened[opened.Count - 1]] <- last
                        opened.RemoveAt(opened.Count - 1)

                if depths[at] >= 0 then
                    opened.Add((at, depths[at]))

                last <- at)

        for index, _ in opened do
            ends[index] <- last

        definitions
        |> Array.choose (fun (index, depth, name) ->
            let length = ends[index] - index + 1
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

    // The remaining fact producers and the canonical traversals, with the MIR verifiers,
    // transforms, contracts and provenance (RR-35).
    static let otherProducers =
        [ "src/Buk.Mir/MirModel.fs"
          "src/Buk.Mir/MirFacts.fs"
          "src/Buk.Mir/MirDeferPlan.fs"
          "src/Buk.Mir/MirReclaimPlan.fs"
          "src/Buk.Mir/MirFlowVerification.fs"
          "src/Buk.Mir/MirCleanupVerification.fs"
          "src/Buk.Mir/MirValueVerification.fs"
          "src/Buk.Mir/MirTransforms.fs"
          "src/Buk.Mir/MirContracts.fs"
          "src/Buk.Mir/MirCallContracts.fs"
          "src/Buk.Mir/Provenance.fs"
          "src/Buk.Mir/MirAuthority.fs"
          "src/Buk.Mir/MirMaterialization.fs"
          "src/Buk.Semantics/Binding/FunctionSummaries.fs"
          "src/Buk.Semantics/Binding/TakeRetention.fs"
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

    static let scan (source: string) =
        FactProducerScan.catchAlls guarded (source.Replace("\r", "").Split '\n')

    // A match over MIR forms in a function `f`: its first arm names MirGoto, then the given arm.
    static let overForms (arm: string) =
        $"    let f value =\n        match value with\n        | MirGoto target -> [ target ]\n        {arm}"

    // A two-subject match whose first arm names the given components.
    static let overPair (first: string) (arm: string) =
        $"    let f left right =\n        match left, right with\n        | {first} -> true\n        {arm}"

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

    [<Theory>]
    [<InlineData("| _ -> []")>]
    [<InlineData("| _ when true -> []")>]
    [<InlineData("| _, _ -> []")>]
    [<InlineData("| (_, _) -> []")>]
    [<InlineData("| (_) -> []")>]
    [<InlineData("| _ as kept -> [ kept ]")>]
    [<InlineData("| _other -> ()")>]
    [<InlineData("| other -> [ other ]")>]
    [<InlineData("| other when other.IsEmpty -> []")>]
    [<InlineData("| (other as kept) -> [ kept ]")>]
    [<InlineData("| MirPanic | _ -> []")>]
    [<InlineData("| MirPanic -> [] | _ -> []")>]
    member _.``the scanner flags every catch-all arm form over guarded forms``(arm: string) =
        Assert.Equal<(int * string) list>([ 4, "f" ], scan (overForms arm))

    [<Theory>]
    [<InlineData("| MirPanic -> []")>]
    [<InlineData("| false -> []")>]
    [<InlineData("| Some(MirPanic | MirReturn _) -> []")>]
    [<InlineData("| MirPanic -> [ value ] |> List.filter (fun item -> item <> value || true)")>]
    [<InlineData("| MirPanic -> [] // | _ -> []")>]
    [<InlineData("| MirPanic -> ignore \"| _ -> []\"; []")>]
    member _.``the scanner leaves named arms, comments and strings alone``(arm: string) =
        Assert.Empty(scan (overForms arm))

    [<Fact>]
    member _.``the scanner ignores catch-alls over unguarded forms``() =
        let overOption =
            "    let f value =\n        match value with\n        | Some local -> Some local\n        | other -> other"

        Assert.Empty(scan overOption)

    [<Fact>]
    member _.``the scanner flags partial tuple wildcards only where siblings name guarded forms``() =
        Assert.Equal<(int * string) list>([ 4, "f" ], scan (overPair "MirReturn _, MirPanic" "| MirGoto _, _ -> false"))

        Assert.Equal<(int * string) list>(
            [ 4, "f" ],
            scan (overPair "MirReturn _, MirPanic" "| MirGoto _, other -> false")
        )

        Assert.Empty(scan (overPair "MirReturn _, Some _" "| MirGoto _, _ -> false"))
        Assert.Empty(scan (overPair "MirReturn _, MirPanic" "| MirGoto _, MirReturn _ -> false"))

    [<Fact>]
    member _.``the scanner reads siblings with nested or-patterns and multi-line arms``() =
        let nestedOr =
            "    let f value =\n        match value with\n        | MirPass(_, (Change | Look), _, _, p) -> true\n        | _ -> false"

        let guardOnNextLine =
            "    let f value =\n        match value with\n        | MirGoto target when\n            target > 0\n            ->\n            [ target ]\n        | _ -> []"

        let patternOverLines =
            "    let f value =\n        match value with\n        | MirGoto(first,\n                  second) -> []\n        | _ -> []"

        let catchAllOverLines =
            "    let f value =\n        match value with\n        | MirGoto target -> [ target ]\n        | _ when\n            true ->\n            []"

        Assert.Equal<(int * string) list>([ 4, "f" ], scan nestedOr)
        Assert.Equal<(int * string) list>([ 7, "f" ], scan guardOnNextLine)
        Assert.Equal<(int * string) list>([ 5, "f" ], scan patternOverLines)
        Assert.Equal<(int * string) list>([ 4, "f" ], scan catchAllOverLines)

    [<Fact>]
    member _.``the scanner flags mid-line arms of one-line matches``() =
        let oneLine =
            "    let f value = match value with MirGoto target -> [ target ] | _ -> []"

        let choose =
            "    let f values =\n        values |> List.choose (function MirGoto target -> Some target | _ -> None)"

        Assert.Equal<(int * string) list>([ 1, "f" ], scan oneLine)
        Assert.Equal<(int * string) list>([ 2, "f" ], scan choose)

    [<Fact>]
    member _.``the scanner keys arms by their full nesting path``() =
        let mutableSibling =
            "let outer () =\n    let mutable count = 0\n    let inner value =\n        match value with\n        | MirGoto target -> [ target ]\n        | _ -> []\n    inner"

        let endedSibling =
            "let outer value =\n    let helper = 1\n    match value with\n    | MirPanic ->\n        match value with\n        | MirGoto target -> [ target ]\n        | _ -> []\n    | _ -> []"

        Assert.Equal<(int * string) list>([ 6, "outer/inner" ], scan mutableSibling)
        Assert.Equal<(int * string) list>([ 7, "outer"; 8, "outer" ], scan endedSibling)
        let edited = "let unrelated () =\n    ()\n\n" + mutableSibling
        Assert.Equal<(int * string) list>([ 9, "outer/inner" ], scan edited)

    [<Fact>]
    member _.``the size scanner measures nested and top-level spans``() =
        let body count =
            List.replicate count "        x ()" |> String.concat "\n"

        let nested = $"let top () =\n    let inner () =\n{body 61}\n    inner ()"
        let lines = nested.Split '\n'
        Assert.Equal<(string * int * int * int) list>([ "top/inner", 2, 62, 60 ], FactProducerScan.oversized lines)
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

        // Every other scanned producer (RR-35: the binder files, HirBorrowedFacts and MirModel
        // included).
        let others = (coreProducers |> List.except borrowModules) @ otherProducers

        ratchet "functions over 150/60 lines in the other fact producers" (observed others) sizeAllowlist
