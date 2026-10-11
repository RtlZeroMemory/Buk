// What this file is:
// The renumbering-invariant parity of sealed MIR for PERF-IDENTITY-001 T4.5 (member MIRID):
// `MirRenumberingParityTests` is an xUnit class of the MIR domain.
// What it does:
// Renders a sealed MIR body (authority and body) with every local replaced by its rank among
// the locals of the function it belongs to (a function's own body, its parameter and source
// tables, an application's template and copy rows), and the package-wide local frontier
// omitted. Every sealed-MIR parity golden row (t1-4, t3-2, t3-3 Primitive, t1-6 Specialized,
// t1-5 SemanticGeneric and Instantiated, which are also t3-fp1's rows), the sealed-phase program
// of StructuralFingerprintTests and SealedShapeParityTests, and DenseParityTests' pinned borrow
// cases (t3-7: admission and conflicts with their work) are compared with the form captured at
// the parent commit 68061041 (tests/fixtures/perf-parity/t4-5.json).
// Why and how:
// T4.5 numbers locals per function, preserving their order within each function. A rank form is
// invariant under exactly that change, so equal rank forms at the parent and here prove that the
// sealed MIR moved by renumbering only (the decided change), while the raw goldens record the new
// values (t4-5-over-*.json overlays, ruling R54). A local outside every function scope is
// rendered raw, so an unscoped table would make the forms differ instead of hiding a change.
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

    let hash (root: obj) =
        let text, unscoped = render root
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant(), unscoped

    /// The authority and body of a sealed MIR body in rank form.
    let sealedForm (admitted: obj) =
        let authority, body = ApplicationLocalsShape.parts admitted
        hash (box (authority, body))

    /// Every sealed-MIR parity golden row (as SealedShape.rows) in rank form.
    let rows (materializationSources: (string * string) list) =
        let corpus task (admitted: Buk.Compiler.CompilerSession -> obj) =
            PrimitiveParity.golden task
            |> Map.toList
            |> List.map (fun (path, _) ->
                $"{task}/{path}", PrimitiveParity.caseSession ("t45-" + task) path (admitted >> sealedForm))

        let sources =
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
        let sealedPhases =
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
        let dense =
            PrimitiveParity.golden "t3-7"
            |> Map.keys
            |> Seq.filter (fun key -> not (key.StartsWith(DenseParity.relationPrefix, StringComparison.Ordinal)))
            |> Seq.toList
            |> List.map (fun path ->
                $"t3-7/{path}",
                PrimitiveParity.caseSession "t45-dense" path (fun session ->
                    let admission =
                        match session.InstantiatedMir() with
                        | Ok _ -> box "ok"
                        | Error problems -> box (sprintf "%A" problems)

                    let conflicts =
                        match session.MirGeneric() with
                        | Ok body ->
                            let mutable work = 0L
                            let conflicts = Pipeline.borrowConflictsWithWork (fun () -> work <- work + 1L) body
                            box (box conflicts, box work)
                        | Error problems -> box (sprintf "%A" problems)

                    hash (box (admission, conflicts))))

        corpus "t1-4" primitive
        @ corpus "t3-2" primitive
        @ corpus "t3-3" primitive
        @ corpus "t1-6" (fun session -> session.SpecializedMir() |> Helpers.get |> box)
        @ sources
        @ sealedPhases
        @ dense

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type MirRenumberingParityTests() =
    [<Fact>]
    member _.``sealed MIR parity rows differ from the parent only by function-local renumbering``() =
        let parent = PrimitiveParity.golden "t4-5"
        let actual = MirRenumbering.rows MaterializationParityTests.Sources
        Assert.Equal<Set<string>>(parent.Keys |> Set.ofSeq, actual |> List.map fst |> Set.ofList)

        let differences =
            actual
            |> List.choose (fun (row, (hash, unscoped)) ->
                if unscoped <> 0 then
                    Some $"{row}: {unscoped} locals belong to no function"
                elif parent[row] <> hash then
                    Some $"{row}: rank form {hash} differs from the parent's {parent[row]}"
                else
                    None)

        Assert.True(List.isEmpty differences, String.Join("\n", differences))
