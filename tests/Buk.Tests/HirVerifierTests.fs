// What this file is:
// HIR/MIR verifier tests. `HirVerifierTests` is one xUnit collection in that domain.
// What it does:
// Admits and rejects structured IR independently of host execution.
// Why and how:
// Async, borrow and core verifier cases are separate collections because they do not share mutable IR. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "mir")>]
type HirVerifierTests() =

    [<Theory;
      InlineData("holder");
      InlineData("orphan");
      InlineData("generic-holder");
      InlineData("mapping");
      Trait("Category", "Callable");
      Trait("Category", "HIR")>]
    member _.``HIR scoped environment exemption requires an actual closure owner``(mutation: string) =
        let bound =
            Helpers.bind
                "module Main; struct Holder { Value: i32; } struct GenericHolder[T] { Value: T; } func Ignore(value: GenericHolder[i32]): i32 { return 42; } func Value(): i32 { return 42; } func Invoke(func action(): i32): i32 { return action(); } func Compose(func action(): i32): i32 { return Invoke(|| action()); } export func Main(): i32 { return Compose(Value); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        hir |> Hir.verify builtins |> Helpers.get |> ignore

        let callable =
            hir.Types
            |> List.find (fun definition ->
                match definition.Kind with
                | HirCallable contract -> contract.Scoped
                | _ -> false)

        let changed =
            if mutation = "orphan" then
                let bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.Name = "Compose" then
                            let statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, value, range) ->
                                        HirReturn(
                                            local,
                                            { value with
                                                Kind = HirInt32Constant 42 },
                                            range
                                        )
                                    | statement -> statement)

                            { body with Statements = statements }
                        else
                            body)

                { hir with Bodies = bodies }
            elif mutation = "generic-holder" then
                let templates =
                    hir.TypeTemplates
                    |> List.map (fun template ->
                        if template.Definition.Name = "GenericHolder" then
                            let fields =
                                template.Definition.Fields
                                |> List.map (fun field -> { field with Type = callable.TypeId })

                            { template with
                                Definition =
                                    { template.Definition with
                                        Fields = fields } }
                        else
                            template)

                { hir with TypeTemplates = templates }
            elif mutation = "mapping" then
                let holderField =
                    (hir.Types |> List.find (fun definition -> definition.Name = "Holder")).Fields.Head.FieldId

                let applications =
                    hir.TypeApplications
                    |> List.map (fun application ->
                        let fields = application.FieldIds |> List.map (fun (_, field) -> holderField, field)
                        { application with FieldIds = fields })

                { hir with
                    TypeApplications = applications }
            else
                let types =
                    hir.Types
                    |> List.map (fun definition ->
                        if definition.Name = "Holder" then
                            let fields =
                                definition.Fields
                                |> List.map (fun field -> { field with Type = callable.TypeId })

                            { definition with Fields = fields }
                        else
                            definition)

                { hir with Types = types }

        match Hir.verify builtins changed with
        | Error problem -> Assert.Contains((if mutation = "mapping" then "HIR023" else "HIR084"), problem)
        | Ok _ -> failwith "scoped storage acquired an unauthenticated closure exemption"
