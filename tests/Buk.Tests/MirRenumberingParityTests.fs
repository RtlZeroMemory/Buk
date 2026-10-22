// What this file is:
// The decided-delta parity of sealed MIR for PERF-IDENTITY-001 (T4.5 member MIRID; FP1 at
// integration, rulings R8, R54, R90): `MirRenumberingParityTests` is an xUnit class of the MIR domain.
// What it does:
// Renders a sealed MIR body (authority and body) with every local replaced by its rank among
// the locals of the function it belongs to (a function's own body, its parameter and source
// tables, an application's template and copy rows), and the package-wide local frontier
// omitted, then takes its decided form: the stable-key fields SYMBOLS adds and the generated
// types' ID1 keys omitted, generated names erased to their kind. Every sealed-MIR parity golden
// row (t1-4, t3-2, t3-3 Primitive, t1-6 Specialized, t1-5 SemanticGeneric and Instantiated, which
// are also t3-fp1's rows), the sealed-phase program of StructuralFingerprintTests and
// SealedShapeParityTests, and DenseParityTests' pinned borrow cases (t3-7: admission and the build's
// SemanticGeneric rejections with their work, re-captured by EXPLAIN-BORROW-QUERY-001, BP-R128) are
// compared with the same form of the parent commit 68061041 (tests/fixtures/perf-parity/t4-5.json,
// computed by this code from the parent's rank texts).
// Why and how:
// The sprint's sealed-MIR goldens were re-captured once in place (FP1, R90, R91). This form is
// invariant under exactly the decided changes that moved them (T4.5's function-local numbering,
// T4.6's MIR stable keys, ID1's generated names and keys), so equal forms prove that nothing else
// moved; the rows that differ are listed with their decision (C5's
// capsule positions, compared in a position-free form). A local outside every function scope is
// rendered raw, so an unscoped table would make the forms differ instead of hiding a change.
// BUK_PARITY_RENDER=<directory> writes each row's rank text there (ParityRender, BP-R258).
namespace Buk.Tests

open System
open System.Collections
open System.Collections.Generic
open System.Reflection
open System.Security.Cryptography
open System.Text
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Microsoft.FSharp.Reflection
open Xunit

// MirRenumbering owns the rank form of a sealed MIR body.
module internal MirRenumbering =
    let private flags = BindingFlags.Public ||| BindingFlags.NonPublic

    let private keyValueType = typedefof<KeyValuePair<_, _>>

    let private functionOf (value: obj) =
        match value with
        | :? FunctionId as functionId -> Some functionId
        | _ -> None

    // The children of `value`, each with the function whose locals it names.
    let rec private children (scope: FunctionId option) (value: obj) : (FunctionId option * string * obj) list =
        match value with
        | null
        | :? string
        | :? LocalId
        | :? FunctionId -> []
        | _ ->
            let valueType = value.GetType()

            if valueType.IsPrimitive || valueType.IsEnum then
                []
            elif FSharpType.IsRecord(valueType, flags) then
                let names = FSharpType.GetRecordFields(valueType, flags) |> Array.map _.Name
                let values = FSharpValue.GetRecordFields(value, flags)

                let field name =
                    Array.tryFindIndex ((=) name) names |> Option.map (fun index -> values[index])

                let own = field "FunctionId" |> Option.bind functionOf |> Option.orElse scope
                let template = field "TemplateFunctionId" |> Option.bind functionOf

                [ for name, child in Array.zip names values do
                      match name, template with
                      | "NextLocal", _ -> ()
                      | "LocalIds", Some template ->
                          for row in child :?> IEnumerable do
                              let parts = FSharpValue.GetTupleFields row
                              yield Some template, "template", parts[0]
                              yield own, "copy", parts[1]
                      | _ -> yield own, name, child ]
            elif valueType.IsGenericType && valueType.GetGenericTypeDefinition() = keyValueType then
                let key = valueType.GetProperty("Key").GetValue value
                let item = valueType.GetProperty("Value").GetValue value
                let own = functionOf key |> Option.orElse scope
                [ own, "key", key; own, "value", item ]
            elif FSharpType.IsTuple valueType then
                let items = FSharpValue.GetTupleFields value
                let own = items |> Array.tryPick functionOf |> Option.orElse scope
                items |> Array.toList |> List.map (fun item -> own, "", item)
            elif (value :? IEnumerable) then
                [ for item in (value :?> IEnumerable) -> (scope, "", item) ]
            elif FSharpType.IsUnion(valueType, flags) then
                let case, items = FSharpValue.GetUnionFields(value, valueType, flags)
                items |> Array.toList |> List.map (fun item -> scope, case.Name, item)
            else
                []

    let private collect (root: obj) =
        let locals = Dictionary<FunctionId option, SortedSet<int>>(HashIdentity.Structural)
        let pending = Stack<FunctionId option * obj>()
        pending.Push(None, root)

        while pending.Count > 0 do
            let scope, value = pending.Pop()

            match value with
            | :? LocalId as local ->
                match locals.TryGetValue scope with
                | true, set -> set.Add(LocalId.value local) |> ignore
                | false, _ -> locals[scope] <- SortedSet [ LocalId.value local ]
            | _ ->
                for childScope, _, child in children scope value do
                    pending.Push(childScope, child)

        locals
        |> Seq.map (fun entry -> entry.Key, (entry.Value |> Seq.mapi (fun rank local -> local, rank + 1) |> dict))
        |> dict

    /// The rank form of `root`, and the number of locals that belong to no function.
    let render (root: obj) =
        let ranks = collect root
        let text = StringBuilder()
        let mutable unscoped = 0

        let rec write scope (value: obj) =
            match value with
            | null -> text.Append "~" |> ignore
            | :? LocalId as local ->
                match scope with
                | Some _ -> text.Append('L').Append(ranks[scope][LocalId.value local]) |> ignore
                | None ->
                    unscoped <- unscoped + 1
                    text.Append("raw").Append(LocalId.value local) |> ignore
            | :? FunctionId as functionId -> text.Append('F').Append(FunctionId.value functionId) |> ignore
            | :? string as value -> text.Append('"').Append(value).Append('"') |> ignore
            | _ when value.GetType().IsPrimitive || value.GetType().IsEnum -> text.Append(value) |> ignore
            | _ ->
                text.Append(value.GetType().Name).Append('(') |> ignore

                for childScope, name, child in children scope value do
                    text.Append(name).Append('=') |> ignore
                    write childScope child
                    text.Append(';') |> ignore

                text.Append(')') |> ignore

        write None root
        text.ToString(), unscoped

    // Removes every `name=<value>;` field of a rank text (a value is quoted or balanced).
    let private dropField (name: string) (text: string) =
        let token = name + "="
        let kept = StringBuilder()
        let mutable index = 0
        let mutable searching = true

        while searching do
            let found = text.IndexOf(token, index, StringComparison.Ordinal)

            if found < 0 then
                kept.Append(text, index, text.Length - index) |> ignore
                searching <- false
            elif found > 0 && text[found - 1] <> '(' && text[found - 1] <> ';' then
                kept.Append(text, index, found + 1 - index) |> ignore
                index <- found + 1
            else
                kept.Append(text, index, found - index) |> ignore
                let mutable cursor = found + token.Length

                if text[cursor] = '"' then
                    cursor <- text.IndexOf('"', cursor + 1) + 1
                else
                    let mutable depth = 0
                    let mutable scanning = true

                    while scanning do
                        match text[cursor] with
                        | '(' ->
                            depth <- depth + 1
                            cursor <- cursor + 1
                        | ')' ->
                            depth <- depth - 1
                            cursor <- cursor + 1
                            scanning <- depth <> 0
                        | ';' when depth = 0 -> scanning <- false
                        | _ -> cursor <- cursor + 1

                if text[cursor] <> ';' then
                    invalidOp $"the rank text's {name} field does not end a field"

                index <- cursor + 1

        kept.ToString()

    // A generated type's stable key (ID1: closure environments and generative domains are keyed
    // from their origins; the parent had no such key).
    let private generatedTypeKey =
        RegularExpressions.Regex(
            @"=KeyValuePair`2\(key=TypeId\(TypeId=\d+;\);value=""[^""]*/(?:closure|defer|generative)/\d+[^""]*"";\);"
        )

    // A generated function's or closure environment's display name in either spelling: the
    // parent's offsets and type IDs, or ID1's origin ordinals.
    let private generatedName =
        RegularExpressions.Regex(
            "\"(closure_at_\\d+|defer_at_\\d+|Closure\\d+|closure_\\d+_environment|closure_\\d+|defer_\\d+)\""
        )

    /// A rank text in the form the decided changes leave invariant: the stable key fields
    /// PERF-IDENTITY-001 T4.5/T4.6 add (`StableKey`, `IdentityPackage`, `StableInterfaceKeys`), the
    /// two metadata fields PERF-PARALLEL-001 adds to every sealed body (`StableFunctionKeys`,
    /// STABLE-FUNCTION-TRANSPORT1; `SourceCoordinates`, SOURCE-COORDINATE-TRANSPORT1; ruling
    /// S5-R118) and the generated types' ID1 keys omitted, and generated names erased to their
    /// kind (ID1). Every other rendered field stays (the anti-vacuity fact below).
    let decidedText (text: string) =
        let text =
            text
            |> dropField "StableKey"
            |> dropField "IdentityPackage"
            |> dropField "StableInterfaceKeys"
            |> dropField "StableFunctionKeys"
            |> dropField "SourceCoordinates"

        generatedName.Replace(
            generatedTypeKey.Replace(text, ""),
            fun (m: RegularExpressions.Match) ->
                let name = m.Groups[1].Value

                if name.StartsWith "Closure" || name.EndsWith "_environment" then
                    "\"env#\""
                elif name.StartsWith "closure" then
                    "\"closure#\""
                else
                    "\"defer#\""
        )

    /// The decided form without function IDs, origin offsets or order: what C5's file-relative
    /// capsule positions leave invariant when they reorder the instances a package materializes.
    let positionFreeText (text: string) =
        let text =
            RegularExpressions.Regex.Replace(
                RegularExpressions.Regex.Replace(decidedText text, @"\bF\d+", "F"),
                @"Origin=TextRange\(Start=\d+;",
                "Origin=TextRange(Start=?;"
            )

        RegularExpressions.Regex.Split(text, "(?<=;)")
        |> Array.sortWith (fun left right -> String.CompareOrdinal(left, right))
        |> String.concat ""

    let digest (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    /// A row's decided-form and position-free hashes, its count of unscoped locals and its rank
    /// text (written under BUK_PARITY_RENDER, BP-R258).
    type Form =
        { Decided: string
          PositionFree: string
          Unscoped: int
          Rendered: string }

    let hash (root: obj) =
        let text, unscoped = render root

        { Decided = digest (decidedText text)
          PositionFree = digest (positionFreeText text)
          Unscoped = unscoped
          Rendered = text }

    /// The authority and body of a sealed MIR body in rank form.
    let sealedForm (admitted: obj) =
        let authority, body = ApplicationLocalsShape.parts admitted
        hash (box (authority, body))

    /// Every sealed-MIR parity golden row (as SealedShape.rows) in rank form.
    let rows group partition partitions (materializationSources: (string * string) list) =
        let select rows =
            rows
            |> List.indexed
            |> List.choose (fun (index, row) -> if index % partitions = partition then Some row else None)

        // BUK_PARITY_RENDER (BP-R258) records a pinned row whose corpus file is gone and goes on.
        let pinned key (row: unit -> Form) =
            if ParityRender.enabled () then
                try
                    [ key, row () ]
                with :? IO.FileNotFoundException ->
                    ParityRender.missing "t4-5" key
                    []
            else
                [ key, row () ]

        let corpus task (admitted: Buk.Compiler.CompilerSession -> obj) =
            PrimitiveParity.golden task
            |> Map.toList
            |> select
            |> List.collect (fun (path, _) ->
                pinned $"{task}/{path}" (fun () ->
                    PrimitiveParity.caseSession ("t45-" + task) path (admitted >> sealedForm)))

        let sources () =
            materializationSources
            |> List.collect (fun (name, source) ->
                try
                    let bound = Helpers.bind source |> Helpers.get
                    let builtins = Helpers.builtins bound.Module.Context
                    let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
                    let generic = Pipeline.lower builtins hir
                    let instantiated = Pipeline.instantiate generic |> Helpers.get

                    [ $"t1-5/{name}/generic", sealedForm (box generic)
                      $"t1-5/{name}/instantiated", sealedForm (box instantiated) ]
                with _ ->
                    [])

        let primitive (session: Buk.Compiler.CompilerSession) =
            session.PrimitiveMir() |> Helpers.get |> box

        // StructuralFingerprintTests' and SealedShapeParityTests' sealed-phase program.
        let sealedPhases () =
            let bound =
                Helpers.bind
                    "module Main; func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Keep(42); }"
                |> Helpers.get

            let builtins = Helpers.builtins bound.Module.Context
            let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
            let generic = Pipeline.lower builtins hir
            let instantiated = Pipeline.instantiate generic |> Helpers.get
            let specialized = Pipeline.specialize instantiated |> Helpers.get
            let primitive = Pipeline.primitive specialized |> Helpers.get
            let ready = Pipeline.codegenReady primitive |> Helpers.get

            [ "sealed-phase/generic", sealedForm (box generic)
              "sealed-phase/instantiated", sealedForm (box instantiated)
              "sealed-phase/specialized", sealedForm (box specialized)
              "sealed-phase/primitive", sealedForm (box primitive)
              "sealed-phase/ready", sealedForm (ApplicationLocalsShape.readyBody ready) ]

        // DenseParityTests' pinned borrow cases (t3-7): admission and the conflicts with their work.
        let dense () =
            PrimitiveParity.golden "t3-7"
            |> Map.keys
            |> Seq.filter (fun key -> not (key.StartsWith(DenseParity.relationPrefix, StringComparison.Ordinal)))
            |> Seq.toList
            |> select
            |> List.collect (fun path ->
                pinned $"t3-7/{path}" (fun () ->
                    PrimitiveParity.caseSession "t45-dense" path (fun session ->
                        let admission =
                            match session.InstantiatedMir() with
                            | Ok _ -> box "ok"
                            | Error problems -> box (PrimitiveParity.failureText problems)

                        let conflicts =
                            match session.MirGeneric() with
                            | Ok body ->
                                let mutable work = 0L
                                // The build's SemanticGeneric rejections (EXPLAIN-BORROW-QUERY-001).
                                let conflicts =
                                    Pipeline.semanticGenericRejectionsWithWork
                                        Production
                                        (MirWork.unmetered (fun () -> work <- work + 1L) ignore)
                                        body

                                box (box conflicts, box work)
                            | Error problems -> box (PrimitiveParity.failureText problems)

                        hash (box (admission, conflicts)))))

        match group with
        | "t1-4"
        | "t3-2"
        | "t3-3" -> corpus group primitive
        | "t1-6" -> corpus group (fun session -> session.SpecializedMir() |> Helpers.get |> box)
        | "t1-5" -> sources ()
        | "sealed-phase" -> sealedPhases ()
        | "t3-7" -> dense ()
        | _ -> invalidArg (nameof group) "unknown sealed MIR parity group"

module internal MirRenumberingParity =
    // C5 (ID1, SYNTAX): capsule positions are file-relative, which reorders the instances this
    // case materializes from Std capsules (their FunctionIds); its position-free form, with
    // FunctionIds, origin offsets and order erased, equals the parent's (`c5/<row>` in t4-5).
    let c5Rows = [ "t1-6/run/memory-safety/carried-loan-channel-create.buk" ]

    let check group partition partitions =

        let actual =
            MirRenumbering.rows group partition partitions MaterializationParityTests.Sources

        for row, form in actual do
            ParityRender.write "t4-5" row form.Decided form.Rendered
            ParityRender.recapture "t4-5" row form.Decided

            if List.contains row c5Rows then
                ParityRender.recapture "t4-5" ("c5/" + row) form.PositionFree

        // The t3-7 rows hash the build's SemanticGeneric rejections, explain borrow's one producer
        // (EXPLAIN-BORROW-QUERY-001, ruling BP-R128); they alone are re-captured, by
        // `BUK_PERF_PARITY_CAPTURE=1` over this group (the `#explain-borrow` note).
        if
            group = "t3-7"
            && Environment.GetEnvironmentVariable "BUK_PERF_PARITY_CAPTURE" = "1"
        then
            actual
            |> List.map (fun (row, form: MirRenumbering.Form) -> row, form.Decided)
            |> PrimitiveParity.writeGolden "t4-5" true

        let parent = PrimitiveParity.golden "t4-5"

        let expected =
            parent.Keys
            |> Seq.filter (fun key -> key.StartsWith(group + "/", StringComparison.Ordinal))
            |> Seq.indexed
            |> Seq.choose (fun (index, key) -> if index % partitions = partition then Some key else None)
            |> Set.ofSeq

        Assert.Equal<Set<string>>(expected, actual |> List.map fst |> Set.ofList)

        Assert.Equal<Set<string>>(
            parent.Keys |> Seq.filter (fun key -> key.StartsWith "c5/") |> Set.ofSeq,
            c5Rows |> List.map (fun row -> "c5/" + row) |> Set.ofList
        )

        let unscoped =
            actual
            |> List.filter (fun (_, form: MirRenumbering.Form) -> form.Unscoped <> 0)
            |> List.map (fun (row, form) -> $"{row}: {form.Unscoped} locals belong to no function")

        Assert.True(List.isEmpty unscoped, String.Join("\n", unscoped))

        let differing =
            actual
            |> List.filter (fun (row, form) -> parent[row] <> form.Decided)
            |> List.map fst
            |> Set.ofList

        // Exactly the listed rows differ in the decided form: anything else is an undecided change.
        // The t3-7 rows were re-captured for explain borrow's producer (BP-R128), so DS1's rows
        // no longer differ from the file.
        Assert.Equal<Set<string>>(Set.intersect expected (Set.ofList c5Rows), differing)

        for row, form in actual do
            if List.contains row c5Rows then
                Assert.Equal(parent["c5/" + row], form.PositionFree)

    let groups =
        [ "t1-4", 0, 1
          "t3-2", 0, 2
          "t3-2", 1, 2
          "t3-3", 0, 3
          "t3-3", 1, 3
          "t3-3", 2, 3
          "t1-6", 0, 1
          "t1-5", 0, 1
          "sealed-phase", 0, 1
          "t3-7", 0, 2
          "t3-7", 1, 2 ]

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingParityTests() =
    [<Fact>]
    member _.``independent groups cover every original sealed MIR parity row once``() =
        let parent = PrimitiveParity.golden "t4-5"

        let expected =
            parent.Keys |> Seq.filter (fun key -> not (key.StartsWith "c5/")) |> Set.ofSeq

        let grouped =
            MirRenumberingParity.groups
            |> List.collect (fun (group, partition, partitions) ->
                parent.Keys
                |> Seq.filter (fun key -> key.StartsWith(group + "/", StringComparison.Ordinal))
                |> Seq.indexed
                |> Seq.choose (fun (index, key) -> if index % partitions = partition then Some key else None)
                |> Seq.toList)

        Assert.Equal<Set<string>>(expected, Set.ofList grouped)
        Assert.Equal(expected.Count, grouped.Length)

    // S5-R118 anti-vacuity control: the decided form drops exactly the two Sprint 5 metadata
    // fields. A change inside either leaves the decided form equal; a change to any other rendered
    // field (a type, block or local number) changes both the decided and the position-free form.
    [<Fact>]
    member _.``the decided form ignores only the decided metadata fields``() =
        let bound =
            Helpers.bind
                "module Main; func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Keep(42); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let primitive =
            Pipeline.lower builtins hir
            |> Pipeline.instantiate
            |> Helpers.get
            |> Pipeline.specialize
            |> Helpers.get
            |> Pipeline.primitive
            |> Helpers.get

        let authority, body = ApplicationLocalsShape.parts (box primitive)
        let text, _ = MirRenumbering.render (box (authority, body))
        let decided = MirRenumbering.digest (MirRenumbering.decidedText text)
        let positionFree = MirRenumbering.digest (MirRenumbering.positionFreeText text)

        // Inserts a character right after the first `name=` that starts a field.
        let mutate (name: string) (text: string) =
            let at = text.IndexOf("(" + name + "=", StringComparison.Ordinal)

            let at =
                if at >= 0 then
                    at
                else
                    text.IndexOf(";" + name + "=", StringComparison.Ordinal)

            Assert.True(at >= 0, $"the rank text has no {name} field")
            let value = at + name.Length + 2
            text.Substring(0, value) + "9" + text.Substring value

        for name in [ "StableFunctionKeys"; "SourceCoordinates" ] do
            let changed = mutate name text
            Assert.NotEqual<string>(text, changed)
            Assert.Equal(decided, MirRenumbering.digest (MirRenumbering.decidedText changed))

        for name in [ "TypeId"; "BlockId"; "LocalId" ] do
            let changed = mutate name text
            Assert.NotEqual<string>(decided, MirRenumbering.digest (MirRenumbering.decidedText changed))
            Assert.NotEqual<string>(positionFree, MirRenumbering.digest (MirRenumbering.positionFreeText changed))

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingReclaim1ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t1-4" 0 1

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingDefer1ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t3-2" 0 2

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingDefer2ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t3-2" 1 2

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingEdgeReclaim1ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t3-3" 0 3

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingEdgeReclaim2ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t3-3" 1 3

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingEdgeReclaim3ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t3-3" 2 3

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingSpecialized1ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t1-6" 0 1

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingMaterialization1ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t1-5" 0 1

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingSealed1ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "sealed-phase" 0 1

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingDense1ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t3-7" 0 2

[<Trait("Slice", "mir"); Trait("Category", "PerfParity")>]
type MirRenumberingDense2ParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by the decided changes``() =
        MirRenumberingParity.check "t3-7" 1 2
