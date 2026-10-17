// What this file is:
// Syntax, package and binding tests. `ClosureContextTests` is one xUnit collection in that domain.
// What it does:
// Parses, binds and lowers source without claiming host execution.
// Why and how:
// Callable and package cases are split so focused filters match their domain. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

// A closure thunk is the bound function whose recorded origin ends in a closure step (decision ID1).
module private GeneratedClosures =
    let isClosure (program: ExecutableProgram) (value: BoundFunction) =
        program.Module.Modules.GeneratedFunctions
        |> Map.tryFind value.FunctionId
        |> Option.exists (fun origin ->
            match List.tryLast origin.Steps with
            | Some(ClosureStep _) -> true
            | Some(DeferStep _)
            | None -> false)

[<Trait("Slice", "syntax")>]
type ClosureContextTests() =

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("[copy copy]", "copy", true)>]
    [<InlineData("[copy copy, copy]", "copy", false)>]
    [<InlineData("[copy copy]", "Set(change copy)", false)>]
    member _.``Copy capture pins its source choice``(captures: string, body: string, admitted: bool) =
        let source =
            $"module Main; func Set(change value: i32): i32 {{ value = 0; return value; }} export func Main(): i32 {{ var copy = 42; let action: func(): i32 = {captures} || {body}; return action(); }}"

        let result = Helpers.parse source |> Binding.bindModule (Helpers.semanticContext ())

        Assert.Equal(admitted, Result.isOk result)

        if admitted then
            Helpers.codegenReadySource source |> ignore

    [<Fact; Trait("Category", "Callable")>]
    member _.``Copy capture requires generic proof``() =
        let source =
            "module Main; func Snapshot[T](value: T): i32 { let action: func(): i32 = [copy value] || 42; return action(); } export func Main(): i32 { return Snapshot(42); }"

        match Helpers.parse source |> Binding.bindModule (Helpers.semanticContext ()) with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | Ok _ -> failwith "unknown generic type acquired Copy authority"

    [<Fact; Trait("Category", "Callable")>]
    member _.``copy remains an ordinary identifier outside its capture modifier``() =
        Helpers.codegenReadySource
            "module Main; export func Main(): i32 { let copy = 42; let action: func(): i32 = [copy] || copy; return action(); }"
        |> ignore

    [<Fact; Trait("Category", "Callable")>]
    member _.``Copy capture rejects non Copy ownership``() =
        let source =
            "module Main; @move_only struct Token { Value: i32; } export func Main(): i32 { let value = Token { Value: 42 }; let action: func(): i32 = [copy value] || value.Value; return action(); }"

        let result = Helpers.parse source |> Binding.bindModule (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM227")
        | Ok _ -> failwith "non-Copy snapshot was admitted"

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("return 42;")>]
    [<InlineData("fail E.Bad;")>]
    member _.``Change owner restoration permits controlled exits``(exit: string) =
        Helpers.codegenReadySource
            $"module Main; union E {{ Bad }} @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Identity(take value: Resource): Resource {{ return take value; }} func Update(change value: Resource): i32 fails E {{ value = Identity(take value); {exit} }} export func Main(): i32 {{ return 42; }}"
        |> ignore

    [<Fact; Trait("Category", "Callable")>]
    member _.``borrowed aggregate observation preserves its owner``() =
        Helpers.codegenReadySource
            "module Main; @move_only struct Token { Value: i32; } union State { Empty, Ready(Token) } func Observe(state: State): i32 { let first = match state { .Empty => 0, .Ready(_) => 21, }; return first + match state { .Empty => 0, .Ready(_) => 21, }; } export func Main(): i32 { let state = State.Ready(Token { Value: 21 }); return Observe(state); }"
        |> ignore

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("Read(take value); return 42;", "was moved out and is not restored before this exit")>]
    [<InlineData("Read(take value); fail E.Bad;", "was moved out and is not restored before this exit")>]
    [<InlineData("value = Panics(take value); return 42;",
                 "was moved out and is not restored where this operation may panic")>]
    member _.``Change owner must be restored on controlled exits``(body: string, expected: string) =
        let source =
            $"module Main; union E {{ Bad }} @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Read(take value: Resource): i32 {{ value.Close(); return 42; }} func Panics(take value: Resource): Resource {{ value.Close(); panic; }} func Update(change value: Resource): i32 fails E {{ {body} }} export func Main(): i32 {{ return 42; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let result =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Result.mapError (sprintf "%A")
            |> Result.map Hir.lower
            |> Result.bind (Hir.verify builtins)
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        match result with
        | Error problem ->
            // The binder reports the unrestored Change owner at the exit itself (SEM207).
            Assert.Contains("SEM207", problem)
            Assert.Contains("Change parameter 'value' " + expected, problem)
        | Ok _ -> failwith "Change owner escaped without restoration"

    [<Theory; Trait("Category", "Callable"); Trait("Category", "HirVerifier")>]
    [<InlineData("holder.State is .Empty", true)>]
    [<InlineData("true", false)>]
    [<InlineData("holder.State is .Ready(_)", false)>]
    [<InlineData("holder.State is .Empty and Fill(change holder)", false)>]
    [<InlineData("Fill(change holder) and holder.State is .Empty", true)>]
    member _.``non Copy field replacement requires current empty case evidence``(condition: string, admitted: bool) =
        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} union State {{ Empty, Ready(Resource) }} struct Holder {{ State: State; @cleanup func Close(take self) {{ Drop(take self.State); return; }} }} func Noop() {{ return; }} func Drop(take state: State) {{ return match state {{ .Empty => Noop(), .Ready(value) => value.Close(), }}; }} func Fill(change holder: Holder): bool {{ if holder.State is .Empty {{ holder.State = State.Ready(Resource {{ Value: 42 }}); }} return true; }} func Update(change holder: Holder) {{ if {condition} {{ holder.State = State.Empty; }} return; }} export func Main(): i32 {{ return 42; }}"

        // The binder owns the evidence (FR1 C10): an unproven replacement is the located
        // SEM203, where it once reached the HIR verifier's HIR044; a proven one verifies.
        match Helpers.bind source with
        | Ok _ when admitted -> Helpers.codegenReadySource source |> ignore
        | Error diagnostics when not admitted ->
            let diagnostic = Assert.Single diagnostics
            Assert.Equal("SEM203", diagnostic.Id)
            Assert.True(diagnostic.Range.IsSome)
            Assert.Contains("prove the field holds an empty case", diagnostic.Message)
        | result -> failwithf "unexpected empty-case admission: %A" result

    // FR1 C10: the HIR verifier re-derives the empty-case facts, and no arm of a match (a
    // value `if` included) starts from another arm's. The first arm of this value `if`
    // proves `holder.State` empty (it returns otherwise); the second replaces it under its
    // own `is` guard, and the program verifies. With that guard removed from the lowered
    // HIR the replacement discards an unproven old value (HIR044), where the first arm's
    // fact once reached the second arm and the program failed only in MIR (MIR057).
    [<Fact; Trait("Category", "Callable"); Trait("Category", "HirVerifier")>]
    member _.``empty case evidence does not cross match arms in HIR verification``() =
        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } union State { Empty, Ready(Resource) } struct Holder { State: State; @cleanup func Close(take self) { Drop(take self.State); return; } } func Noop() { return; } func Drop(take state: State) { return match state { .Empty => Noop(), .Ready(value) => value.Close(), }; } func Update(change holder: Holder, c: bool): i32 { let n = if c { if not (holder.State is .Empty) { return 0; } 1 } else { if holder.State is .Empty { holder.State = State.Ready(Resource { Value: 2 }); } 2 }; return n; } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let program = Hir.lower bound
        Hir.verify builtins program |> Helpers.get |> ignore
        let mutable stripped = 0

        let rec statements list =
            list
            |> List.collect (function
                | HirIf(_, [ HirFieldAssignment _ as update ], [], _) ->
                    stripped <- stripped + 1
                    [ update ]
                | HirIf(condition, yes, no, origin) -> [ HirIf(condition, statements yes, statements no, origin) ]
                | HirLocalDeclaration(local, mutable', value, origin) ->
                    [ HirLocalDeclaration(local, mutable', expression value, origin) ]
                | statement -> [ statement ])

        and expression (value: HirExpression) =
            match value.Kind with
            | HirMatch(subject, before, arms, after) ->
                { value with
                    Kind =
                        HirMatch(
                            subject,
                            before,
                            arms
                            |> List.map (fun arm ->
                                { arm with
                                    Value = expression arm.Value }),
                            after
                        ) }
            | HirBlockValue(body, tail) ->
                { value with
                    Kind = HirBlockValue(statements body, tail) }
            | _ -> value

        let bodies =
            program.Bodies
            |> List.map (fun body ->
                if body.Name = "Update" then
                    { body with
                        Statements = statements body.Statements }
                else
                    body)

        Assert.Equal(1, stripped)

        match Hir.verify builtins { program with Bodies = bodies } with
        | Error problem -> Assert.Contains("HIR044 field update discarding an obligation", problem)
        | Ok _ -> failwith "an empty-case fact of one arm proved another arm's replacement"

    // EMPTY-CASE-EVIDENCE-001 (E5): the HIR verifier re-derives the new evidence forms itself
    // and trusts nothing the binder proved. A loop between the `is` test and the replacement
    // keeps the fact, and the false edge of `is .Ready(_)` on a two-case union proves `.Empty`;
    // both verify. With the evidence removed from the lowered HIR (the guarding `if` flattened,
    // or the early-return test deleted, or a block registering a deferred refill moved before the
    // replacement) the replacement discards an unproven old value (HIR044).
    [<Theory; Trait("Category", "Callable"); Trait("Category", "HirVerifier")>]
    [<InlineData("loop")>]
    [<InlineData("complement")>]
    [<InlineData("defer")>]
    member _.``empty case evidence through a loop and a complement is re-derived in HIR verification``(form: string) =
        let update =
            match form with
            | "loop" ->
                "func Update(change holder: Holder, n: i32) { var i = 0; if holder.State is .Empty { while i < n { i = i + 1; } holder.State = State.Ready(Resource { Value: 2 }); } return; }"
            | "defer" ->
                // The block registering the deferred refill follows the update in the source; the
                // forged HIR moves it before the update, where its exit refills the slot (review F1).
                "func Fill(change holder: Holder) { if holder.State is .Empty { holder.State = State.Ready(Resource { Value: 7 }); } return; } func Update(change holder: Holder) { if holder.State is .Empty { holder.State = State.Ready(Resource { Value: 2 }); { defer { Fill(change holder); } } } return; }"
            | _ ->
                "func Update(change holder: Holder) { if holder.State is .Ready(_) { return; } holder.State = State.Ready(Resource { Value: 2 }); return; }"

        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } union State { Empty, Ready(Resource) } struct Holder { State: State; @cleanup func Close(take self) { Drop(take self.State); return; } } func Noop() { return; } func Drop(take state: State) { return match state { .Empty => Noop(), .Ready(value) => value.Close(), }; } "
            + update
            + " export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let program = Hir.lower bound
        Hir.verify builtins program |> Helpers.get |> ignore
        let mutable forged = 0

        let hasUpdate =
            List.exists (function
                | HirFieldAssignment _ -> true
                | _ -> false)

        let statements list =
            list
            |> List.collect (function
                | HirIf(_, yes, [], _) when form = "loop" && hasUpdate yes ->
                    forged <- forged + 1
                    yes
                | HirIf(_, _, [], _) when form = "complement" ->
                    forged <- forged + 1
                    []
                | HirIf(condition, [ update; deferred ], [], range) when form = "defer" ->
                    forged <- forged + 1
                    [ HirIf(condition, [ deferred; update ], [], range) ]
                | statement -> [ statement ])

        let bodies =
            program.Bodies
            |> List.map (fun body ->
                if body.Name = "Update" then
                    { body with
                        Statements = statements body.Statements }
                else
                    body)

        Assert.Equal(1, forged)

        match Hir.verify builtins { program with Bodies = bodies } with
        | Error problem -> Assert.Contains("HIR044 field update discarding an obligation", problem)
        | Ok _ -> failwith "a field replacement verified without its empty-case evidence"

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``inferred Take cannot acquire a borrowed alias``(generic: bool) =
        let declaration =
            if generic then
                "func Borrow[T](value: T): i32 { let alias = value; let work: func take(): i32 = || Consume(take alias); return work(); }"
            else
                "func Borrow(value: Token): i32 { let alias = value; let work: func take(): i32 = || Consume(take alias); return work(); }"

        let source =
            "module Main; @move_only struct Token { Value: i32; } func Consume[T](take value: T): i32 { return 42; } "
            + declaration
            + " export func Main(): i32 { let token = Token { Value: 42 }; return Borrow(token); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let result =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Result.mapError (sprintf "%A")
            |> Result.map Hir.lower
            |> Result.bind (Hir.verify builtins)
            |> Result.map (Pipeline.lower builtins)
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        match result with
        | Error problem ->
            // A generic alias of a Look parameter is borrowed like a concrete one (decision GC4).
            ignore generic
            Assert.Contains("SEM207", problem)
        | Ok _ -> failwith "borrowed alias acquired owning capture authority"

    [<Fact; Trait("Category", "Callable")>]
    member _.``pinned Look Copy capture retires only its invocation local``() =
        let source =
            "module Main; func Consume(take value: i32): i32 { return value; } export func Main(): i32 { let value = 21; let action: func take(): i32 = [value] || Consume(take value); return action() + value; }"

        let program = Helpers.bind source |> Helpers.get
        let main = program.Module.Functions |> List.find (fun value -> value.Name = "Main")

        let capture =
            main.Body.Statements
            |> List.pick (function
                | BoundLocalDeclaration(_, _, { Kind = BoundClosedThunk(_, captures, _, _) }, _) ->
                    Some(snd (Assert.Single captures))
                | _ -> None)

        match capture.Kind with
        | BoundPass(_, Look, false, None, _) -> ()
        | value -> failwithf "pinned Look capture acquired ownership: %A" value

        Helpers.codegenReadySource source |> ignore

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("[resource]", "Consume(take resource)")>]
    [<InlineData("", "ConsumeAfter(PanicBefore(), take resource)")>]
    [<InlineData("[take resource]", "ConsumeAfter(PanicBefore(), take resource)")>]
    member _.``Take capture cannot substitute caller cleanup for body ownership``(captures: string, body: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Consume(take value: Resource): i32 {{ let result = value.Value; value.Close(); return result; }} func ConsumeAfter(code: i32, take value: Resource): i32 {{ value.Close(); return code; }} func PanicBefore(): i32 {{ panic; }} export func Main(): i32 {{ use resource = Resource {{ Value: 42 }}; let action: scoped func take(): i32 = {captures} || {body}; return action(); }}"

        let context = Helpers.semanticContext ()

        let result =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Result.mapError (sprintf "%A")
            |> Result.map Hir.lower
            |> Result.bind (Hir.verify (Helpers.builtins context))
            |> Result.map (Pipeline.lower (Helpers.builtins context))
            |> Result.bind MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        match result with
        | Error problem ->
            Assert.Contains(
                // An explicit Take capture is a Take parameter of the body and an
                // implicit one is proven by capture inference; the binder reports both
                // at the call that may panic (MP1), ahead of the HIR046 tripwire. A Look
                // capture cannot take the resource at all (SEM207).
                (if captures = "[resource]" then
                     "Look parameter ownership cannot be transferred"
                 else
                     "SEM170"),
                problem
            )
        | Ok _ -> failwith "body ownership was supplied by an unrelated caller cleanup"

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("var value = 21; let action: func take(): i32 = || Consume(take value); return value;")>]
    [<InlineData("var value = 21; let action: func(): i32 = || Consume(take value); return action();")>]
    [<InlineData("var value = 21; let action: func take(): i32 = [] || Consume(take value); return action();")>]
    [<InlineData("var value = 21; let action: func take(): i32 = || Set(change value) + Consume(take value); return action();")>]
    member _.``principal Take capture preserves retirement and pinned authority``(body: string) =
        let source =
            $"module Main; func Consume(take value: i32): i32 {{ return value; }} func Set(change value: i32): i32 {{ value = 42; return value; }} export func Main(): i32 {{ {body} }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.NotEmpty diagnostics
        | Ok _ -> failwith "invalid Take capture authority was admitted"

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("[take owner]")>]
    [<InlineData("")>]
    member _.``principal Take capture transfers a custom cleanup owner whole``(captures: string) =
        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} struct Wrapper {{ Value: Resource; Tag: i32; @cleanup func Close(take self) {{ self.Value.Close(); return; }} }} func ConsumeWrapper(take value: Wrapper): i32 {{ let result = value.Value.Value; value.Close(); return result; }} func Run(take owner: Wrapper): i32 {{ use action: scoped must_drop func take(): i32 = {captures} || ConsumeWrapper(take owner); return action(); }} export func Main(): i32 {{ return Run(take Wrapper {{ Value: Resource {{ Value: 42 }}, Tag: 7 }}); }}"

        Helpers.codegenReadySource source |> ignore

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("[take owner]")>]
    [<InlineData("")>]
    member _.``principal Take capture follows admitted whole owner field``(captures: string) =
        let source =
            $"module Main; @move_only struct Resource {{ Value: i32; }} struct Wrapper {{ Value: Resource; Tag: i32; }} func Consume(take value: Resource): i32 {{ return value.Value; }} func Run(take owner: Wrapper): i32 {{ let actionValue: scoped func take(): i32 = {captures} || Consume(take owner.Value); use action = take actionValue; return action(); }} export func Main(): i32 {{ return Run(take Wrapper {{ Value: Resource {{ Value: 42 }}, Tag: 7 }}); }}"

        Helpers.codegenReadySource source |> ignore

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("", true)>]
    [<InlineData("take ", false)>]
    member _.``principal Copy passing does not infer an owning capture``(mode: string, admitted: bool) =
        let source =
            $"module Main; func Consume(take value: i32): i32 {{ return value; }} export func Main(): i32 {{ let value = 21; let work: func(): i32 = || Consume({mode}value); return work() + value; }}"

        match Helpers.bind source with
        | Ok program when admitted ->
            let closure =
                program.Module.Functions |> List.find (GeneratedClosures.isClosure program)

            Assert.Equal(Look, (Assert.Single closure.Parameters).Mode)
        | Error diagnostics when not admitted -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM015")
        | result -> failwithf "unexpected Copy capture admission: %A" result

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("Set(change state)", "[change state]")>]
    [<InlineData("Apply(|| Set(change state))", "[change state]")>]
    [<InlineData("Set(change state) + state", "[change state]")>]
    member _.``principal Change capture preserves normalized authority``(body: string, pinned: string) =
        let normalize captures =
            let source =
                $"module Main; func Set(change value: i32): i32 {{ value = 42; return value; }} func Apply(func change action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ var state = 0; return Apply({captures} || {body}); }}"

            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let program =
                Helpers.parse source
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get

            let captureModes =
                program.Module.Functions
                |> List.filter (GeneratedClosures.isClosure program)
                |> List.map (fun value -> value.Parameters |> List.map _.Mode)

            Assert.All(captureModes, fun modes -> Assert.Equal(Change, Assert.Single modes))
            Assert.Equal((if body.StartsWith("Apply") then 2 else 1), captureModes.Length)

            if body.StartsWith("Apply") then
                let outer, innerId, innerCaptures =
                    program.Module.Functions
                    |> List.pick (fun value ->
                        if GeneratedClosures.isClosure program value then
                            match value.Body.Statements with
                            | [ BoundReturn(_,
                                            { Kind = BoundCall(_,
                                                               _,
                                                               _,
                                                               [ { Kind = BoundPass(_,
                                                                                    _,
                                                                                    _,
                                                                                    _,
                                                                                    { Kind = BoundClosedThunk(innerId,
                                                                                                              captures,
                                                                                                              _,
                                                                                                              _) }) } ]) },
                                            _) ] -> Some(value, innerId, captures)
                            | _ -> None
                        else
                            None)

                match snd (Assert.Single innerCaptures) with
                | { Kind = BoundPass(_, Change, false, None, { Kind = BoundLocal local }) } ->
                    Assert.Equal((Assert.Single outer.Parameters).LocalId, local)
                | value -> failwithf "unexpected nested capture: %A" value

                let inner =
                    program.Module.Functions |> List.find (fun value -> value.FunctionId = innerId)

                Assert.Equal(Change, (Assert.Single inner.Parameters).Mode)

            let hir = program |> Hir.lower |> Hir.verify builtins |> Helpers.get

            let mir =
                hir
                |> Pipeline.lower builtins
                |> MirText.instantiate
                |> Result.bind MirText.specialize
                |> Result.bind MirText.primitive
                |> Result.bind MirText.codegenReady
                |> Helpers.get

            Hir.dump hir, Pipeline.dump mir

        let explicit = normalize pinned
        let inferred = normalize ""
        // Nested explicit capture IDs are allocated before the inner body; inferred IDs follow it.
        if not (body.StartsWith("Apply")) then
            Assert.Equal<(string * string)>(explicit, inferred)

    [<Theory; Trait("Category", "Callable")>]
    [<InlineData("let", "change ", "", "Set(change state)")>]
    [<InlineData("var", "", "", "Set(change state)")>]
    [<InlineData("var", "change ", "[state]", "Set(change state)")>]
    [<InlineData("var", "change ", "[]", "Set(change state)")>]
    [<InlineData("var", "change ", "[state]", "Apply(|| Set(change state))")>]
    member _.``principal Change capture preserves authority constraints``
        (binding: string, mode: string, captures: string, body: string)
        =
        let source =
            $"module Main; func Set(change value: i32): i32 {{ value = 42; return value; }} func Apply(func change action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ {binding} state = 0; var action: func {mode}(): i32 = {captures} || {body}; return action(); }}"

        match Helpers.bind source with
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun value ->
                    value.Id = "SEM119"
                    || value.Id = "SEM015"
                    || value.Id = "SEM122"
                    || value.Id = "SEM227"
            )
        | Ok _ -> failwith "invalid capture authority was admitted"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("[] || 42")>]
    [<InlineData("[left] || Apply(|| left)")>]
    [<InlineData("|| left + right")>]
    member _.``explicit and inferred closure sets preserve valid captures``(closure: string) =
        let source =
            $"module Main; func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ let left = 20; let right = 22; return Apply({closure}); }}"

        let context = Helpers.semanticContext ()

        Helpers.parse source
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "HirVerifier")>]
    [<InlineData("", "", "value")>]
    [<InlineData("change ", "change ", "Set(change value)")>]
    [<InlineData("take ", "take ", "Consume(take value)")>]
    member _.``contextual closure parameter preserves normalized authority``
        (mode: string, explicitMode: string, body: string)
        =
        let source parameterMode =
            $"module Main; func Set(change value: i32): i32 {{ value = 42; return value; }} func Consume(take value: i32): i32 {{ return value; }} func Apply(func action({mode}i32): i32): i32 {{ var input = 42; return action({mode}input); }} export func Main(): i32 {{ return Apply(|{parameterMode}value| {body}); }}"

        let normalized text =
            let context = Helpers.semanticContext ()
            let builtins = Helpers.builtins context

            let program =
                Helpers.parse text
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get

            let closure =
                program.Module.Functions |> List.find (GeneratedClosures.isClosure program)

            let hir = program |> Hir.lower |> Hir.verify builtins |> Helpers.get

            let expected =
                if mode = "change " then Change
                elif mode = "take " then Take
                else Look

            Assert.Equal(expected, (Assert.Single closure.Parameters).Mode)

            let mir =
                hir
                |> Pipeline.lower builtins
                |> MirText.instantiate
                |> Result.bind MirText.specialize
                |> Result.bind MirText.primitive
                |> Result.bind MirText.codegenReady
                |> Helpers.get

            Hir.dump hir, Pipeline.dump mir

        Assert.Equal<(string * string)>(normalized (source explicitMode), normalized (source ""))

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("[]", "left", "SEM015")>]
    [<InlineData("[left]", "left + right", "SEM015")>]
    [<InlineData("[left]", "Apply(|| right)", "SEM015")>]
    member _.``explicit closure capture sets reject unlisted free variables``
        (captures: string, body: string, code: string)
        =
        let source =
            $"module Main; func Apply(func action(): i32): i32 {{ return action(); }} export func Main(): i32 {{ let left = 20; let right = 22; return Apply({captures} || {body}); }}"

        match Helpers.bind source with
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun value -> value.Id = code && value.Message.Contains("explicit capture list")
            )
        | Ok _ -> failwith "an explicit capture set admitted an unlisted free variable"

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("", "change ")>]
    [<InlineData("change ", "take ")>]
    [<InlineData("take ", "change ")>]
    member _.``explicit closure parameter authority still constrains the context``(expected: string, actual: string) =
        let source =
            $"module Main; func Apply(func action({expected}i32): i32): i32 {{ var value = 42; return action({expected}value); }} export func Main(): i32 {{ return Apply(|{actual}value| value); }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun value -> value.Id = "SEM227")
        | Ok _ -> failwith "an incompatible explicit closure parameter was admitted"
