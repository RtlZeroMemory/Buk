// What this file is:
// HIR/MIR verifier tests. `MirBorrowTests` is one xUnit collection in that domain.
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
type MirBorrowTests() =

    // The precedence of a recovery problem does not depend on write order: a user-caused
    // rule dominates an invariant recorded before or after it.
    [<Fact; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``recovery problems let a user rule dominate an invariant in either order``() =
        let rule =
            { Rule = BorrowedResultEscape BorrowEscapeWitness.unnamed
              FunctionId = FunctionId.create 1
              Location = None
              SourceLocal = None }

        let fresh () =
            RecoveryProblem.create MirDiagnosticOrder.unmapped

        let ruleThenInvariant = fresh ()
        RecoveryProblem.setRule ruleThenInvariant rule "MIR061 user"
        RecoveryProblem.set ruleThenInvariant (Some "MIR061 invariant")
        Assert.Equal(Some "MIR061 user", ruleThenInvariant.Problem)
        Assert.Equal(Some rule, ruleThenInvariant.Rule)

        let ruleThenClear = fresh ()
        RecoveryProblem.setRule ruleThenClear rule "MIR061 user"
        RecoveryProblem.set ruleThenClear None
        Assert.Equal(Some "MIR061 user", ruleThenClear.Problem)

        let invariantThenRule = fresh ()
        RecoveryProblem.set invariantThenRule (Some "MIR061 invariant")
        RecoveryProblem.setRule invariantThenRule rule "MIR061 user"
        Assert.Equal(Some "MIR061 user", invariantThenRule.Problem)
        Assert.Equal(Some rule, invariantThenRule.Rule)

        let invariantOnly = fresh ()
        RecoveryProblem.set invariantOnly (Some "MIR061 invariant")
        RecoveryProblem.set invariantOnly (Some "MIR062 later invariant")
        Assert.Equal(Some "MIR062 later invariant", invariantOnly.Problem)
        Assert.Equal(None, invariantOnly.Rule)

        let ruleOnly = fresh ()
        RecoveryProblem.setRule ruleOnly rule "MIR061 user"
        Assert.Equal(Some "MIR061 user", ruleOnly.Problem)
        Assert.Equal(Some rule, ruleOnly.Rule)

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``indexed mutation independently requires mutable backing in HIR and MIR``() =
        let bound =
            Helpers.bind "module Main; export func Main(): i32 { var values = [0]; values[0] = 42; return values[0]; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound

        let immutable =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirLocalDeclaration(local, _, value, origin) ->
                                        HirLocalDeclaration(local, false, value, origin)
                                    | statement -> statement) }) }

        match Hir.verify builtins immutable with
        | Error _ -> ()
        | Ok _ -> failwith "HIR admitted indexed mutation of immutable backing"

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | MirDeclareLocal(local, _, typeId) ->
                                                            MirDeclareLocal(local, false, typeId)
                                                        | instruction -> instruction) }) }) })
                generic

        match result with
        | Error _ -> ()
        | Ok _ -> failwith "MIR admitted indexed mutation of immutable backing"

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``callback return expressions preserve stored parameter origins``(ready: bool) =
        let bound =
            Helpers.bind
                "module Main; view struct Holder { Saved: Span[u8]; Count: usize; } func Apply(func change action(): usize [noalloc, no_panic, no_trap]): usize [noalloc, no_panic, no_trap] { return action(); } func Save(change destination: Holder, borrowed: Span[u8]): Span[u8] { var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { return Apply(|| { local = Holder { Saved: destination.Saved, Count: borrowed.Count() }; return 0; }); }); destination = local; return borrowed; } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound

        let applyId =
            hir.Bodies |> List.find (fun body -> body.Name = "Apply") |> _.FunctionId

        let saveId =
            hir.Bodies |> List.find (fun body -> body.Name = "Save") |> _.FunctionId

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let admit =
            if ready then
                let body =
                    generic
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Helpers.get

                fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite body
            else
                fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic

        let mutable embedded = 0
        let mutable retained = 0

        let rewrite retain (program: UncheckedMir) =
            let holder =
                program.Types |> List.find (fun definition -> definition.Name = "Holder")

            let saved = holder.Fields |> List.find (fun field -> field.Name = "Saved")

            let rewriteBody (body: MirFunction) =
                let rewriteInstruction =
                    function
                    | (MirInitializeLocal(local, ({ Kind = MirProduct(owner, fields) } as value)) | MirStoreLocal(local,
                                                                                                                  ({ Kind = MirProduct(owner,
                                                                                                                                       fields) } as value))) when
                        retain && owner = holder.TypeId && body.FunctionId <> saveId
                        ->
                        let borrowed =
                            body.Parameters |> List.find (fun parameter -> parameter.Type = saved.Type)

                        retained <- retained + 1

                        let fields =
                            fields
                            |> List.map (fun (field, value) ->
                                let replacement =
                                    if field = saved.FieldId then
                                        { Kind = MirLoadLocal borrowed.LocalId
                                          Type = borrowed.Type }
                                    else
                                        value

                                field, replacement)

                        MirStoreLocal(
                            local,
                            { value with
                                Kind = MirProduct(owner, fields) }
                        )
                    | instruction -> instruction

                let blocks =
                    body.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions = block.Instructions |> List.map rewriteInstruction })

                let terminalCall =
                    if body.FunctionId = saveId then
                        None
                    else
                        blocks
                        |> List.tryPick (fun block ->
                            match block.Terminator with
                            | Some(MirInvokeNoPanic(target, arguments, _))
                            | Some(MirInvokePanic(target, arguments, _, _)) when target = applyId ->
                                Some(
                                    block,
                                    { Kind = MirCall(target, arguments)
                                      Type = body.ResultType }
                                )
                            | Some(MirReturn _) ->
                                block.Instructions
                                |> List.tryPick (function
                                    | MirEvaluate({ Kind = MirCall(target, _) } as value)
                                    | MirSnapshotLocal(_, ({ Kind = MirCall(target, _) } as value))
                                    | (MirInitializeLocal(_, ({ Kind = MirCall(target, _) } as value)) | MirStoreLocal(_,
                                                                                                                       ({ Kind = MirCall(target,
                                                                                                                                         _) } as value))) when
                                        target = applyId
                                        ->
                                        Some(block, value)
                                    | _ -> None)
                            | _ -> None)

                match terminalCall with
                | Some(block, value) ->
                    embedded <- embedded + 1

                    let instructions =
                        block.Instructions
                        |> List.filter (function
                            | MirEvaluate candidate
                            | MirSnapshotLocal(_, candidate)
                            | (MirInitializeLocal(_, candidate) | MirStoreLocal(_, candidate)) when candidate = value ->
                                false
                            | _ -> true)

                    { body with
                        Blocks =
                            [ { block with
                                  Instructions = instructions
                                  Terminator = Some(MirReturn value) } ] }
                | None -> { body with Blocks = blocks }

            { program with
                Functions = program.Functions |> List.map rewriteBody }

        let unchanged = admit (rewrite false)

        if ready then
            match unchanged with
            | Error problem -> Assert.Contains("MIR064 CodegenReady body differs from authenticated content", problem)
            | Ok _ -> failwith "sealed CodegenReady rewrite was admitted"
        else
            unchanged |> Helpers.get

        Assert.Equal(1, embedded)
        Assert.Equal(0, retained)
        embedded <- 0
        let result = admit (rewrite true)
        Assert.Equal(1, embedded)
        Assert.Equal(1, retained)

        match result with
        | Error problem when ready ->
            Assert.True(
                problem.Contains("MIR061")
                || problem.Contains("MIR064 CodegenReady body differs from authenticated content"),
                problem
            )
        // The forged body no longer derives its Verified contract (MIR062, BA6 P6), or the
        // borrow check finds the retaining mutation (MIR061).
        | Error problem ->
            Assert.True(
                problem.Contains("MIR061")
                || problem.Contains("MIR062 verified relation contract"),
                problem
            )
        | Ok _ -> failwith "callback return expression lost retaining mutation"

    [<Theory;
      InlineData(false, false);
      InlineData(true, false);
      InlineData(false, true);
      InlineData(true, true);
      Trait("Category", "MIR");
      Trait("Category", "BorrowCore")>]
    member _.``returned relation and narrow access summary cannot hide a parameter store``
        (ready: bool, retarget: bool)
        =
        let source =
            "module Main; view struct Holder { Saved: Span[u8]; Count: usize; } func Echo(change destination: Holder, borrowed: Span[u8]): Span[u8] { destination.Count = 1; return borrowed; } export func Main(): i32 { var kept: [u8; 1] = [3]; var bytes: [u8; 1] = [42]; var holder = Holder { Saved: kept.AsSpan(), Count: 0 }; let echoed = Echo(change holder, bytes.AsSpan()); let count = echoed.Count(); bytes = [7]; if count == 1 and holder.Count == 1 { return 42; } return 0; }"

        let source =
            source
            + " func Unused(change holder: Holder, source: Span[u8]) { let unused: func change(): Span[u8] = || { holder.Count = 1; return source; }; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound

        let echoId =
            hir.Bodies |> List.find (fun body -> body.Name = "Echo") |> _.FunctionId

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get

        let admit =
            if ready then
                let body =
                    generic
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Helpers.get

                fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite body
            else
                fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic

        let mutable changed = 0
        let mutable retargeted = 0

        let rewrite retain (program: UncheckedMir) =
            let holder =
                program.Types |> List.find (fun definition -> definition.Name = "Holder")

            let saved = holder.Fields |> List.find (fun field -> field.Name = "Saved")
            let count = holder.Fields |> List.find (fun field -> field.Name = "Count")
            let echo = program.Functions |> List.find (fun body -> body.FunctionId = echoId)

            { program with
                Functions =
                    program.Functions
                    |> List.map (fun body ->
                        { body with
                            Blocks =
                                body.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirStoreField(target, [ (owner, field) ], _) when
                                                    retain
                                                    && body.FunctionId = echo.FunctionId
                                                    && owner = holder.TypeId
                                                    && field = count.FieldId
                                                    ->
                                                    let borrowed =
                                                        body.Parameters
                                                        |> List.find (fun parameter -> parameter.Type = saved.Type)

                                                    Assert.Contains(
                                                        RelationDescriptor.relations body.Relations,
                                                        function
                                                        | SharedBorrow({ Root = ResultRoot }, _) -> true
                                                        | _ -> false
                                                    )

                                                    changed <- changed + 1

                                                    MirStoreField(
                                                        target,
                                                        [ holder.TypeId, saved.FieldId ],
                                                        { Kind = MirLoadLocal borrowed.LocalId
                                                          Type = borrowed.Type }
                                                    )
                                                | MirSnapshotLocal(local,
                                                                   ({ Kind = MirClosedThunk(_,
                                                                                            captures,
                                                                                            resultType,
                                                                                            failureType,
                                                                                            cleanup) } as value)) when
                                                    retarget
                                                    ->
                                                    retargeted <- retargeted + 1

                                                    MirSnapshotLocal(
                                                        local,
                                                        { value with
                                                            Kind =
                                                                MirClosedThunk(
                                                                    echo.FunctionId,
                                                                    captures,
                                                                    resultType,
                                                                    failureType,
                                                                    cleanup
                                                                ) }
                                                    )
                                                | (MirInitializeLocal(local,
                                                                      ({ Kind = MirClosedThunk(_,
                                                                                               captures,
                                                                                               resultType,
                                                                                               failureType,
                                                                                               cleanup) } as value)) | MirStoreLocal(local,
                                                                                                                                     ({ Kind = MirClosedThunk(_,
                                                                                                                                                              captures,
                                                                                                                                                              resultType,
                                                                                                                                                              failureType,
                                                                                                                                                              cleanup) } as value))) when
                                                    retarget
                                                    ->
                                                    retargeted <- retargeted + 1

                                                    MirStoreLocal(
                                                        local,
                                                        { value with
                                                            Kind =
                                                                MirClosedThunk(
                                                                    echo.FunctionId,
                                                                    captures,
                                                                    resultType,
                                                                    failureType,
                                                                    cleanup
                                                                ) }
                                                    )
                                                | instruction -> instruction) }) }) }

        let unchanged = admit (rewrite false)

        if ready && retarget then
            match unchanged with
            | Error problem -> Assert.Contains("MIR064 CodegenReady body differs from authenticated content", problem)
            | Ok _ -> failwith "sealed CodegenReady rewrite was admitted"
        else
            unchanged |> Helpers.get

        Assert.Equal(0, changed)
        Assert.Equal((if retarget then 1 else 0), retargeted)
        retargeted <- 0
        let result = admit (rewrite true)
        Assert.Equal(1, changed)
        Assert.Equal((if retarget then 1 else 0), retargeted)

        match result with
        | Error problem when ready ->
            Assert.True(
                problem.Contains("MIR061")
                || problem.Contains("MIR064 CodegenReady body differs from authenticated content"),
                problem
            )
        // The forged body no longer derives its Verified contract (MIR062, BA6 P6), or the
        // borrow check finds the retaining store (MIR061).
        | Error problem ->
            Assert.True(
                problem.Contains("MIR061 borrowed result cannot escape into field storage")
                || problem.Contains("MIR062 verified relation contract"),
                problem
            )
        | Ok _ -> failwith "valid returned relation hid the retaining store"

    [<Fact; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``callback retention checks actual body despite a stale narrow access summary``() =
        let source =
            "module Main; view struct Holder { Saved: Span[u8]; Count: usize; } func Apply(func change action(): usize): usize { return action(); } func Probe(change holder: Holder, change buffer: MutableSpan[u8]) { var replacement = Holder { Saved: holder.Saved, Count: 0 }; let borrowed = Holder { Saved: buffer.AsSpan(), Count: 1 }; let independent = Holder { Saved: holder.Saved, Count: 1 }; Apply(|| { replacement = Holder { Saved: independent.Saved, Count: borrowed.Count }; return 0; }); holder = replacement; } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get
        let mutable changed = 0

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    let holder = program.Types |> List.find (fun value -> value.Name = "Holder")
                    let saved = holder.Fields |> List.find (fun field -> field.Name = "Saved")
                    let count = holder.Fields |> List.find (fun field -> field.Name = "Count")

                    let functions =
                        program.Functions
                        |> List.map (fun body ->
                            let rewrite =
                                function
                                | (MirInitializeLocal(target, ({ Kind = MirProduct(typeId, fields) } as value)) | MirStoreLocal(target,
                                                                                                                                ({ Kind = MirProduct(typeId,
                                                                                                                                                     fields) } as value))) when
                                    typeId = holder.TypeId
                                    && (body.Parameters
                                        |> List.exists (fun parameter ->
                                            parameter.LocalId = target && parameter.Mode = Change))
                                    ->
                                    match fields |> List.tryFind (fst >> (=) count.FieldId) with
                                    | Some(_, { Kind = MirField(borrowed, _) }) ->
                                        changed <- changed + 1

                                        let fields =
                                            fields
                                            |> List.map (fun (field, child) ->
                                                if field = saved.FieldId then
                                                    field,
                                                    { Kind = MirField(borrowed, saved.FieldId)
                                                      Type = saved.Type }
                                                else
                                                    field, child)

                                        MirStoreLocal(
                                            target,
                                            { value with
                                                Kind = MirProduct(typeId, fields) }
                                        )
                                    | _ -> MirStoreLocal(target, value)
                                | instruction -> instruction

                            let blocks =
                                body.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions = List.map rewrite block.Instructions })

                            { body with Blocks = blocks })

                    { program with Functions = functions })
                generic

        Assert.Equal(1, changed)

        match result with
        // The forged body no longer derives its Verified contract (MIR062, BA6 P6), or the
        // borrow check finds the retention (MIR061).
        | Error problem ->
            Assert.True(
                problem.Contains("MIR061 borrowed result cannot escape into whole Change storage")
                || problem.Contains("MIR062 verified relation contract"),
                problem
            )
        | Ok _ -> failwith "a stale access summary hid callback retention"

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR"); Trait("Category", "Cleanup")>]
    member _.``outgoing failure preserves unrelated and armed cleanup obligations``(armed: bool) =
        let body =
            if armed then
                "use owner = Resource { Value: 42 }; fail Envelope.Owned(take owner);"
            else
                "use owner = Resource { Value: 23 }; owner.Close(); fail Envelope.Owned(Resource { Value: 42 });"

        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] {{ return; }} }} union Envelope {{ Owned(Resource) }} func Run(): i32 fails Envelope {{ {body} }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let run = hir.Bodies |> List.find (fun body -> body.Name = "Run")
        let cleanup = hir.Bodies |> List.find (fun body -> body.IsCleanup)

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let ready =
            generic
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let mutable changed = 0

        let admit =
            if armed then
                fun forge -> Pipeline.tryAdmitSemanticGenericUnchecked forge generic
            else
                fun forge -> Pipeline.tryAdmitCodegenReadyUnchecked forge ready

        let result =
            admit (fun program ->
                { program with
                    Functions =
                        program.Functions
                        |> List.map (fun body ->
                            if body.FunctionId <> run.FunctionId then
                                body
                            else
                                let blocks =
                                    body.Blocks
                                    |> List.map (fun block ->
                                        let instructions =
                                            block.Instructions
                                            |> List.choose (fun instruction ->
                                                match instruction with
                                                | (MirInitializeLocal(local,
                                                                      ({ Kind = MirSumCase(owner,
                                                                                           case,
                                                                                           [ { Kind = MirTransfer(true,
                                                                                                                  Some _,
                                                                                                                  value) } ]) } as stored)) | MirStoreLocal(local,
                                                                                                                                                            ({ Kind = MirSumCase(owner,
                                                                                                                                                                                 case,
                                                                                                                                                                                 [ { Kind = MirTransfer(true,
                                                                                                                                                                                                        Some _,
                                                                                                                                                                                                        value) } ]) } as stored))) when
                                                    armed
                                                    ->
                                                    changed <- changed + 1

                                                    Some(
                                                        MirStoreLocal(
                                                            local,
                                                            { stored with
                                                                Kind =
                                                                    MirSumCase(
                                                                        owner,
                                                                        case,
                                                                        [ { Kind = MirTransfer(true, None, value)
                                                                            Type = value.Type } ]
                                                                    ) }
                                                        )
                                                    )
                                                | MirEvaluate { Kind = MirCall(target, _) } when
                                                    not armed && target = cleanup.FunctionId
                                                    ->
                                                    changed <- changed + 1
                                                    None
                                                | _ -> Some instruction)

                                        let terminator =
                                            match block.Terminator with
                                            | Some(MirInvokeNoPanic(target, _, success)) when
                                                not armed && target = cleanup.FunctionId
                                                ->
                                                changed <- changed + 1
                                                Some(MirGoto success)
                                            | value -> value

                                        { block with
                                            Instructions = instructions
                                            Terminator = terminator })

                                { body with Blocks = blocks }) })

        Assert.Equal(1, changed)

        match result with
        | Error problem ->
            Assert.Contains(
                (if armed then
                     "MIR052 active cleanup owner escapes into storage"
                 else
                     "MIR057 fallible Take owner escapes failure"),
                problem
            )
        | Ok _ -> failwith "outgoing failure hid an independent cleanup obligation"

    [<Theory;
      InlineData(false, false, false);
      InlineData(false, false, true);
      InlineData(false, true, false);
      InlineData(false, true, true);
      InlineData(true, false, false);
      InlineData(true, false, true);
      InlineData(true, true, false);
      InlineData(true, true, true);
      Trait("Category", "MIR");
      Trait("Category", "SemanticCore")>]
    member _.``outgoing return and failure cannot claim borrowed ownership``
        (change: bool, failure: bool, wrapped: bool)
        =
        let mode = if change then "change " else ""
        let signature = if failure then ": i32 fails Resource" else ": Resource"
        let exit = if failure then "fail" else "return"

        let source =
            $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Run({mode}borrowed: Resource){signature} {{ {exit} Resource {{ Value: 42 }}; }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let run = hir.Bodies |> List.find (fun body -> body.Name = "Run")
        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins
        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get
        let mutable changed = 0

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun body ->
                                if body.FunctionId <> run.FunctionId then
                                    body
                                else
                                    let parameter = Assert.Single body.Parameters

                                    let loaded =
                                        { Kind = MirLoadLocal parameter.LocalId
                                          Type = parameter.Type }

                                    let outgoing =
                                        if wrapped then
                                            { loaded with
                                                Kind = MirTransfer(false, None, loaded) }
                                        else
                                            loaded

                                    let blocks =
                                        body.Blocks
                                        |> List.map (fun block ->
                                            match block.Terminator with
                                            | Some(MirReturn _) when not failure ->
                                                changed <- changed + 1

                                                { block with
                                                    Terminator = Some(MirReturn outgoing) }
                                            | Some(MirFail _) when failure ->
                                                changed <- changed + 1

                                                { block with
                                                    Terminator = Some(MirFail outgoing) }
                                            | _ -> block)

                                    { body with Blocks = blocks }) })
                generic

        Assert.Equal(1, changed)

        // The borrowed-parameter rule owns both exits; the produced return value is a plain
        // store (no transfer spill is left behind for MIR056 to see).
        match result with
        | Error problem -> Assert.Contains("MIR032 borrowed non-Copy parameter", problem)
        | Ok _ -> failwith "outgoing borrowed value acquired ownership"

    [<Theory;
      InlineData("direct", true);
      InlineData("transfer", true);
      InlineData("product-borrowed", true);
      InlineData("product-independent", false);
      InlineData("whole-borrowed", true);
      InlineData("whole-independent", false);
      InlineData("whole-ready-borrowed", true);
      InlineData("whole-ready-independent", false);
      InlineData("sum-borrowed", true);
      InlineData("sum-independent", false);
      Trait("Category", "MIR");
      Trait("Category", "BorrowCore")>]
    member _.``compiler borrowed field stores follow selected result paths``(shape: string, reject: bool) =
        let source =
            "module Main; view struct Holder { Saved: Span[u8]; Count: usize; } view struct Pair { Borrowed: Span[u8]; Independent: Span[u8]; } union Choice { Pair(Span[u8], Span[u8]) } func Probe(change holder: Holder, change buffer: MutableSpan[u8]) { let borrowed = buffer.AsSpan(); let pair = Pair { Borrowed: borrowed, Independent: holder.Saved }; let choice = Choice.Pair(borrowed, holder.Saved); let counts = match choice { .Pair(a, b) => a.Count() + b.Count(), }; holder.Count = counts; } export func Main(): i32 { return 42; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Helpers.get
        let mutable rewritten = 0

        let admit =
            if shape.StartsWith("whole-ready-") then
                let ready =
                    generic
                    |> Pipeline.instantiate
                    |> Result.bind Pipeline.specialize
                    |> Result.bind Pipeline.primitive
                    |> Result.bind Pipeline.codegenReady
                    |> Helpers.get

                fun rewrite -> Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready
            else
                fun rewrite -> Pipeline.tryAdmitSemanticGenericUnchecked rewrite generic

        let result =
            admit (fun body ->
                let holder = body.Types |> List.find (fun value -> value.Name = "Holder")
                let saved = holder.Fields |> List.find (fun field -> field.Name = "Saved")
                let count = holder.Fields |> List.find (fun field -> field.Name = "Count")
                let pair = body.Types |> List.find (fun value -> value.Name = "Pair")
                let borrowedField = pair.Fields |> List.find (fun field -> field.Name = "Borrowed")

                let independentField =
                    pair.Fields |> List.find (fun field -> field.Name = "Independent")

                let choice = body.Types |> List.find (fun value -> value.Name = "Choice")
                let case = Assert.Single choice.Cases

                let functions =
                    body.Functions
                    |> List.map (fun function' ->
                        let borrowed =
                            function'.Blocks
                            |> List.collect _.Instructions
                            |> List.tryPick (function
                                | MirSnapshotLocal(_, ({ Kind = MirUnary(MirMutableSpanAsSpan, _) } as value))
                                | (MirInitializeLocal(_, ({ Kind = MirUnary(MirMutableSpanAsSpan, _) } as value)) | MirStoreLocal(_,
                                                                                                                                  ({ Kind = MirUnary(MirMutableSpanAsSpan,
                                                                                                                                                     _) } as value))) ->
                                    Some value
                                | _ -> None)

                        match borrowed with
                        | None -> function'
                        | Some borrowed ->
                            let receiver =
                                function'.Parameters
                                |> List.find (fun parameter -> parameter.Type = holder.TypeId)

                            let blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    let instructions =
                                        block.Instructions
                                        |> List.collect (fun instruction ->
                                            match instruction with
                                            | MirSnapshotLocal(_,
                                                               ({ Kind = MirCasePayload(_, caseId, field, _) } as value))
                                            | (MirInitializeLocal(_,
                                                                  ({ Kind = MirCasePayload(_, caseId, field, _) } as value)) | MirStoreLocal(_,
                                                                                                                                             ({ Kind = MirCasePayload(_,
                                                                                                                                                                      caseId,
                                                                                                                                                                      field,
                                                                                                                                                                      _) } as value))) when
                                                shape.StartsWith("sum-")
                                                && caseId = case.CaseId
                                                && field = case.Fields[if reject then 0 else 1].FieldId
                                                ->
                                                rewritten <- rewritten + 1

                                                [ instruction
                                                  MirStoreField(
                                                      receiver.LocalId,
                                                      [ holder.TypeId, saved.FieldId ],
                                                      value
                                                  ) ]
                                            | _ -> [ instruction ])
                                        |> List.map (function
                                            | MirStoreField(local, [ (typeId, field) ], _) when
                                                typeId = holder.TypeId
                                                && field = count.FieldId
                                                && not (shape.StartsWith("sum-"))
                                                ->
                                                let independent =
                                                    { Kind =
                                                        MirField(
                                                            { Kind = MirLoadLocal local
                                                              Type = holder.TypeId },
                                                            saved.FieldId
                                                        )
                                                      Type = saved.Type }

                                                let value =
                                                    match shape with
                                                    | "transfer" ->
                                                        { borrowed with
                                                            Kind = MirTransfer(false, None, borrowed) }
                                                    | "product-borrowed"
                                                    | "product-independent"
                                                    | "whole-borrowed"
                                                    | "whole-independent"
                                                    | "whole-ready-borrowed"
                                                    | "whole-ready-independent" ->
                                                        let product =
                                                            { Kind =
                                                                MirProduct(
                                                                    pair.TypeId,
                                                                    [ borrowedField.FieldId, borrowed
                                                                      independentField.FieldId, independent ]
                                                                )
                                                              Type = pair.TypeId }

                                                        { Kind =
                                                            MirField(
                                                                product,
                                                                (if reject then
                                                                     borrowedField.FieldId
                                                                 else
                                                                     independentField.FieldId)
                                                            )
                                                          Type = saved.Type }
                                                    | _ -> borrowed

                                                rewritten <- rewritten + 1

                                                if shape.StartsWith("whole-") then
                                                    MirStoreLocal(
                                                        local,
                                                        { Kind =
                                                            MirProduct(
                                                                holder.TypeId,
                                                                [ saved.FieldId, value
                                                                  count.FieldId,
                                                                  { Kind = MirUnsignedConstant 1UL
                                                                    Type = count.Type } ]
                                                            )
                                                          Type = holder.TypeId }
                                                    )
                                                else
                                                    MirStoreField(local, [ holder.TypeId, saved.FieldId ], value)
                                            | instruction -> instruction)

                                    { block with
                                        Instructions = instructions })

                            { function' with Blocks = blocks })

                { body with Functions = functions })

        Assert.Equal(1, rewritten)

        if shape.StartsWith("whole-ready-") && not reject then
            match result with
            | Error problem -> Assert.Contains("MIR064 CodegenReady body differs from authenticated content", problem)
            | Ok _ -> failwith "sealed CodegenReady rewrite was admitted"
        elif reject then
            match result with
            | Error problem ->
                Assert.Contains(
                    (if shape = "transfer" then
                         "MIR056 invalid storage transfer placement"
                     elif shape.StartsWith("whole-") then
                         "MIR061 borrowed result cannot escape into whole Change storage"
                     else
                         "MIR061 borrowed result cannot escape into field storage"),
                    problem
                )
            | Ok _ -> failwith "borrowed selected result escaped into field storage"
        else
            // The ownership verifier admits the independent store. The forgery moves the
            // store from `Count` to `Saved`, so P6's access re-derivation, which runs after
            // the verifier (BORROW-OWNERS-001 S1b), is what rejects the forged body.
            match result with
            | Error problem -> Assert.Contains("MIR062 verified access contract", problem)
            | Ok _ -> failwith "a forged body kept an access contract it does not derive"

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR"); Trait("Category", "Callable")>]
    member _.``lowered fallible use requires cleanup on every controlled exit``(removeAll: bool) =
        let ready =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Work(take resource: Resource, stop: bool): i32 fails i32 { use owned = take resource; if stop { panic; } return 42; } export func Main(): i32 { use resource = Resource { Value: 1 }; return Work(take resource, false) catch { _ => 0, }; }"

        let body = Pipeline.value ready

        let resource =
            body.Types
            |> List.find (fun definition -> definition.Name = "Resource")
            |> _.TypeId

        let cleanup =
            body.Functions
            |> List.find (fun function' -> function'.IsCleanup && function'.OwnerTypeId = Some resource)
            |> _.FunctionId

        let work =
            body.Functions
            |> List.find (fun function' ->
                function'.FailureType.IsSome
                && function'.Parameters
                   |> List.exists (fun parameter -> parameter.Mode = Take && parameter.Type = resource))

        let parameter =
            work.Parameters
            |> List.find (fun parameter -> parameter.Mode = Take && parameter.Type = resource)
            |> _.LocalId

        let owned =
            work.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | (MirInitializeLocal(local, { Kind = MirTransfer(true, _, { Kind = MirLoadLocal source }) }) | MirStoreLocal(local,
                                                                                                                              { Kind = MirTransfer(true,
                                                                                                                                                   _,
                                                                                                                                                   { Kind = MirLoadLocal source }) })) when
                    source = parameter
                    ->
                    Some local
                | _ -> None)

        let mutable removed = 0

        let rewrite (body: UncheckedMir) =
            let functions =
                body.Functions
                |> List.map (fun function' ->
                    if function'.FunctionId <> work.FunctionId then
                        function'
                    else
                        let blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                if not removeAll && block.Terminator <> Some MirPanic then
                                    block
                                else
                                    let instructions =
                                        block.Instructions
                                        |> List.filter (function
                                            | MirEvaluate { Kind = MirCall(target,
                                                                           [ { Kind = MirPass(0,
                                                                                              Take,
                                                                                              true,
                                                                                              _,
                                                                                              { Kind = MirLoadLocal local }) } ]) } when
                                                target = cleanup && local = owned
                                                ->
                                                removed <- removed + 1
                                                false
                                            | _ -> true)

                                    { block with
                                        Instructions = instructions })

                        { function' with Blocks = blocks })

            { body with Functions = functions }

        match Pipeline.tryAdmitCodegenReadyUnchecked rewrite ready with
        | Error message ->
            Assert.Equal((if removeAll then 2 else 1), removed)
            Assert.Contains((if removeAll then "MIR057" else "MIR055"), message)
        | Ok _ -> failwith "missing lowered cleanup was admitted"

    [<Theory; Trait("Category", "HirVerifier"); Trait("Category", "MirVerifier")>]
    [<InlineData(false, "call")>]
    [<InlineData(true, "call")>]
    [<InlineData(false, "return")>]
    [<InlineData(true, "return")>]
    [<InlineData(false, "field")>]
    [<InlineData(true, "field")>]
    member _.``borrowed parameter authority cannot replace ownership at phase admission``
        (change: bool, operation: string)
        =
        let mode = if change then Change else Look

        let declaration =
            match operation with
            | "return" -> "func Run(take value: Resource): Resource { return take value; }"
            | "field" -> "func Run(take value: Wrapper): i32 { return Consume(take value.Value); }"
            | _ -> "func Run(take value: Resource): i32 { return Consume(take value); }"

        let source =
            "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } struct Wrapper { Value: Resource; Tag: i32; } func Consume(take value: Resource): i32 { let result = value.Value; value.Close(); return result; } "
            + declaration
            + " export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let verified = Hir.verify builtins hir |> Helpers.get
        let run = hir.Bodies |> List.find (fun body -> body.Name = "Run")

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = run.FunctionId then
                            { body with
                                Parameters =
                                    body.Parameters |> List.map (fun parameter -> { parameter with Mode = mode }) }
                        else
                            body) }

        match Hir.verify builtins forged with
        | Error problem -> Assert.Contains("borrowed non-Copy parameter", problem)
        | Ok _ -> failwith "HIR admitted borrowed owner retirement"

        let generic = Pipeline.lower builtins verified

        let mismatched =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun body ->
                                if body.FunctionId = run.FunctionId then
                                    { body with
                                        Parameters =
                                            body.Parameters
                                            |> List.map (fun parameter -> { parameter with Mode = mode }) }
                                else
                                    body) })
                generic

        match mismatched with
        | Error problem -> Assert.Contains("MIR061", problem)
        | Ok _ -> failwith "MIR admitted mismatched access authority"

        let prefix = if change then "change " else ""

        let borrowedDeclaration =
            match operation with
            | "return" -> $"func Run({prefix}value: Resource): Resource {{ return Resource {{ Value: 42 }}; }}"
            | "field" -> $"func Run({prefix}value: Wrapper): i32 {{ return 42; }}"
            | _ -> $"func Run({prefix}value: Resource): i32 {{ return 42; }}"

        let borrowedContext = Helpers.semanticContext ()
        let borrowedBuiltins = Helpers.builtins borrowedContext

        let borrowedHir =
            Helpers.parse (source.Replace(declaration, borrowedDeclaration))
            |> Binding.bindModule borrowedContext
            |> Result.bind (EntryPoint.validateExecutable borrowedBuiltins)
            |> Helpers.get
            |> Hir.lower

        let borrowedRun = borrowedHir.Bodies |> List.find (fun body -> body.Name = "Run")
        let consume = borrowedHir.Bodies |> List.find (fun body -> body.Name = "Consume")

        let borrowedGeneric =
            borrowedHir
            |> Hir.verify borrowedBuiltins
            |> Helpers.get
            |> Pipeline.lower borrowedBuiltins

        let mutable replaced = 0

        let forgedMir =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun body ->
                                if body.FunctionId <> borrowedRun.FunctionId then
                                    body
                                else
                                    let parameter = Assert.Single body.Parameters

                                    let loaded =
                                        { Kind = MirLoadLocal parameter.LocalId
                                          Type = parameter.Type }

                                    let payload =
                                        if operation = "field" then
                                            let wrapper =
                                                program.Types
                                                |> List.find (fun definition -> definition.TypeId = parameter.Type)

                                            let field =
                                                wrapper.Fields |> List.find (fun field -> field.Name = "Value")

                                            { Kind = MirField(loaded, field.FieldId)
                                              Type = field.Type }
                                        else
                                            loaded

                                    let retired =
                                        if operation = "return" then
                                            { Kind = MirTransfer(true, None, payload)
                                              Type = payload.Type }
                                        else
                                            { Kind =
                                                MirCall(
                                                    consume.FunctionId,
                                                    [ { Kind = MirPass(0, Take, true, None, payload)
                                                        Type = payload.Type } ]
                                                )
                                              Type = borrowedBuiltins.I32 }

                                    { body with
                                        Blocks =
                                            body.Blocks
                                            |> List.map (fun block ->
                                                match block.Terminator with
                                                | Some(MirReturn { Kind = MirLoadLocal returned }) when
                                                    operation = "return"
                                                    ->
                                                    { block with
                                                        Instructions =
                                                            block.Instructions
                                                            |> List.map (function
                                                                | (MirInitializeLocal(local, _) | MirStoreLocal(local,
                                                                                                                _)) when
                                                                    local = returned
                                                                    ->
                                                                    replaced <- replaced + 1
                                                                    MirStoreLocal(local, retired)
                                                                | instruction -> instruction) }
                                                | Some(MirReturn _) ->
                                                    replaced <- replaced + 1

                                                    { block with
                                                        Terminator = Some(MirReturn retired) }
                                                | _ -> block) }) })
                borrowedGeneric

        Assert.Equal(1, replaced)

        match forgedMir with
        | Error problem -> Assert.Contains("MIR032 borrowed non-Copy parameter", problem)
        | Ok _ -> failwith "MIR admitted borrowed owner retirement"

    [<Theory; Trait("Category", "Callable"); Trait("Category", "HirVerifier")>]
    [<InlineData("[take resource]")>]
    [<InlineData("")>]
    member _.``Take capture disarms caller cleanup only at construction``(captures: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                $"module Main; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Consume(take value: Resource): i32 {{ let result = value.Value; value.Close(); return result; }} export func Main(): i32 {{ use resource = Resource {{ Value: 42 }}; use action: scoped must_drop func take(): i32 = {captures} || Consume(take resource); return action(); }}"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let main = hir.Bodies |> List.find (fun body -> body.Name = "Main")

        let callerCleanup, resource =
            main.Statements
            |> List.pick (function
                | HirUse(cleanup, local, _, { Kind = HirProduct _ }, _) -> Some(cleanup, local)
                | _ -> None)

        let closureId, captured =
            main.Statements
            |> List.pick (function
                | HirUse(_, _, _, { Kind = HirClosedThunk(target, values, _, _) }, _) ->
                    Some(target, snd (Assert.Single values))
                | _ -> None)

        match captured.Kind with
        | HirPass(_, Take, true, Some cleanup, { Kind = HirLocal local }) ->
            Assert.Equal(callerCleanup, cleanup)
            Assert.Equal(resource, local)
        | value -> failwithf "unexpected construction capture: %A" value

        let mutable changed = 0

        let forgeStatement statement =
            match statement with
            | HirReturn(local,
                        ({ Kind = HirCall(target,
                                          failureType,
                                          failure,
                                          [ ({ Kind = HirPass(index, Take, true, None, nested) } as argument) ]) } as value),
                        origin) ->
                changed <- changed + 1

                let argument =
                    { argument with
                        Kind = HirPass(index, Take, true, Some callerCleanup, nested) }

                HirReturn(
                    local,
                    { value with
                        Kind = HirCall(target, failureType, failure, [ argument ]) },
                    origin
                )
            | value -> value

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId <> closureId then
                            body
                        else
                            { body with
                                Statements = body.Statements |> List.map forgeStatement }) }

        Assert.Equal(1, changed)

        match Hir.verify builtins forged with
        | Error problem -> Assert.Contains("HIR047", problem)
        | Ok _ -> failwith "caller cleanup ID leaked into the generated body"

    // CALLABLE-ENV-DROP-001 (CE1): the storage variant of the plan test below. An unmarked
    // closure that took a Box has a plan with one `Reclaims` entry and no action; CodegenReady
    // rejects the plan with the reclaim omitted, and with a reclaim of a capture it did not take.
    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR")>]
    member _.``CodegenReady authenticates storage-only closure environment plans``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Read(take b: Box[i32]): i32 { return b.IntoInner(); } func Run(in storage: Allocator): i32 { let b = Box[i32].Create(5) catch { _ => trap, }; let action: func take(): i32 = [take b] || Read(take b); return action() + 37; } export func Main(in storage: Allocator): i32 { return Run(); }"

        let valid = Pipeline.value ready

        let captures, cleanup =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | MirInitializeLocal(_, { Kind = MirClosedThunk(_, captures, _, _, cleanup) })
                | MirStoreLocal(_, { Kind = MirClosedThunk(_, captures, _, _, cleanup) }) when not captures.IsEmpty ->
                    Some(captures, cleanup)
                | _ -> None)

        Assert.Empty(cleanup.Actions)
        Assert.Empty(cleanup.Origins)
        let field, _ = Assert.Single(captures)
        let reclaimed, _ = Assert.Single(cleanup.Reclaims)
        Assert.Equal(field, reclaimed)

        let forge rewrite =
            let thunk (value: MirValue) =
                match value.Kind with
                | MirClosedThunk(target, captures, resultType, failureType, cleanup) when not captures.IsEmpty ->
                    { value with
                        Kind = MirClosedThunk(target, captures, resultType, failureType, rewrite cleanup) }
                | _ -> value

            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | MirInitializeLocal(local, value) ->
                                                    MirInitializeLocal(local, thunk value)
                                                | MirStoreLocal(local, value) -> MirStoreLocal(local, thunk value)
                                                | instruction -> instruction) }) }) }

        for name, forged in
            [ "omitted", forge (fun cleanup -> { cleanup with Reclaims = [] })
              "foreign",
              forge (fun cleanup ->
                  { cleanup with
                      Reclaims = cleanup.Reclaims |> List.map (fun (_, typeId) -> FieldId.create 999, typeId) }) ] do
            match Pipeline.tryAdmitUnchecked (Pipeline.builtins ready) forged with
            | Error problem -> Assert.Contains("MIR079", problem)
            | Ok _ -> failwith $"CodegenReady admitted a {name} closure storage reclaim"

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR")>]
    member _.``CodegenReady authenticates closure environment cleanup plans``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let validReady =
            Helpers.codegenReadySource
                "module Main; @must_drop struct Resource { Value: i32; @cleanup func Close(take self) { return; } } func Alternate(take value: Resource) [noalloc, no_panic, no_trap] { value.Close(); return; } func Consume(take value: Resource): i32 { let result = value.Value; value.Close(); return result; } export func Main(): i32 { use first = Resource { Value: 20 }; use second = Resource { Value: 22 }; use action: scoped must_drop func take(): i32 = [take first, take second] || Consume(take first) + Consume(take second); return action(); }"

        let valid = Pipeline.value validReady

        let captures, cleanup =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.pick (function
                | (MirInitializeLocal(_, { Kind = MirClosedThunk(_, captures, _, _, cleanup) }) | MirStoreLocal(_,
                                                                                                                { Kind = MirClosedThunk(_,
                                                                                                                                        captures,
                                                                                                                                        _,
                                                                                                                                        _,
                                                                                                                                        cleanup) })) when
                    cleanup.Actions.Length > 1
                    ->
                    Some(captures, cleanup)
                | _ -> None)

        let expectedCleanupOrder = captures |> List.map fst |> List.rev

        let actualCleanupOrder =
            cleanup.Actions
            |> List.collect (function
                | MirClosureDeferredThunk(_, captures) ->
                    captures
                    |> List.choose (fun (field, mode, _) -> if mode = Take then Some field else None)
                | MirClosureStaticCleanup(field, _, _)
                | MirClosureIntrinsicCleanup(field, _, _)
                | MirClosureCallableCleanup(field, _) -> [ field ])

        Assert.Equal<FieldId list>(expectedCleanupOrder, actualCleanupOrder)

        let mutable changed = false

        let omitCleanup (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) when
                not cleanup.Actions.IsEmpty || not cleanup.Reclaims.IsEmpty
                ->
                changed <- true

                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { Origins = []
                              Actions = []
                              Reclaims = [] }
                        ) }
            | _ -> value

        let forged =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                    MirStoreLocal(local, omitCleanup value)
                                                | instruction -> instruction) }) }) }

        Assert.True(changed)

        match Pipeline.tryAdmitUnchecked builtins forged with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted an omitted closure cleanup plan"

        let mutable reordered = false

        let reorderCleanup (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) when cleanup.Actions.Length > 1 ->
                reordered <- true

                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { cleanup with
                                Actions = List.rev cleanup.Actions }
                        ) }
            | _ -> value

        let reorderedBody =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                    MirStoreLocal(local, reorderCleanup value)
                                                | instruction -> instruction) }) }) }

        Assert.True(reordered)

        Assert.True(
            Pipeline.tryAdmitUnchecked builtins reorderedBody
            |> Helpers.rejectedBeforeAuthority
        )

        let originalCleanupTarget, cleanupType =
            valid.Functions
            |> List.collect _.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | (MirInitializeLocal(_, { Kind = MirClosedThunk(_, _, _, _, cleanup) }) | (MirInitializeLocal(_,
                                                                                                               { Kind = MirClosedThunk(_,
                                                                                                                                       _,
                                                                                                                                       _,
                                                                                                                                       _,
                                                                                                                                       cleanup) }) | MirStoreLocal(_,
                                                                                                                                                                   { Kind = MirClosedThunk(_,
                                                                                                                                                                                           _,
                                                                                                                                                                                           _,
                                                                                                                                                                                           _,
                                                                                                                                                                                           cleanup) }))) ->
                    cleanup.Actions
                    |> List.tryPick (function
                        | MirClosureStaticCleanup(_, typeId, target) -> Some(target, typeId)
                        | _ -> None)
                | _ -> None)
            |> List.head

        let alternateCleanupTarget =
            valid.Functions
            |> List.find (fun function' ->
                function'.FunctionId <> originalCleanupTarget
                && function'.Parameters |> List.map _.Mode = [ Take ]
                && function'.Parameters |> List.map _.Type = [ cleanupType ]
                && function'.ResultType = builtins.Unit
                && function'.FailureType.IsNone)
            |> _.FunctionId

        let forgeCleanupAction rewrite (value: MirValue) =
            match value.Kind with
            | MirClosedThunk(target, captures, resultType, failureType, cleanup) ->
                { value with
                    Kind =
                        MirClosedThunk(
                            target,
                            captures,
                            resultType,
                            failureType,
                            { cleanup with
                                Actions = cleanup.Actions |> List.map rewrite }
                        ) }
            | _ -> value

        let forgeBody rewrite =
            { valid with
                Functions =
                    valid.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                                                    MirStoreLocal(local, forgeCleanupAction rewrite value)
                                                | instruction -> instruction) }) }) }

        let substitutedTarget =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) when target = originalCleanupTarget ->
                    MirClosureStaticCleanup(field, typeId, alternateCleanupTarget)
                | action -> action)

        match Pipeline.tryAdmitUnchecked builtins substitutedTarget with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted a same-signature closure cleanup target substitution"

        let coordinatedTargetSubstitution =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) when target = originalCleanupTarget ->
                    MirClosureStaticCleanup(field, typeId, alternateCleanupTarget)
                | action -> action)

        let coordinatedTargetSubstitution =
            { coordinatedTargetSubstitution with
                Functions =
                    coordinatedTargetSubstitution.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | (MirInitializeLocal(local,
                                                                      ({ Kind = MirClosedThunk(target,
                                                                                               captures,
                                                                                               resultType,
                                                                                               failureType,
                                                                                               cleanup) } as value)) | MirStoreLocal(local,
                                                                                                                                     ({ Kind = MirClosedThunk(target,
                                                                                                                                                              captures,
                                                                                                                                                              resultType,
                                                                                                                                                              failureType,
                                                                                                                                                              cleanup) } as value))) ->
                                                    let origins =
                                                        cleanup.Origins
                                                        |> List.map (fun (cleanupId, action) ->
                                                            cleanupId,
                                                            match action with
                                                            | MirClosureStaticCleanup(field, typeId, target) when
                                                                target = originalCleanupTarget
                                                                ->
                                                                MirClosureStaticCleanup(
                                                                    field,
                                                                    typeId,
                                                                    alternateCleanupTarget
                                                                )
                                                            | other -> other)

                                                    MirStoreLocal(
                                                        local,
                                                        { value with
                                                            Kind =
                                                                MirClosedThunk(
                                                                    target,
                                                                    captures,
                                                                    resultType,
                                                                    failureType,
                                                                    { cleanup with Origins = origins }
                                                                ) }
                                                    )
                                                | instruction -> instruction) }) }) }

        match Pipeline.tryAdmitCodegenReadyUnchecked (fun _ -> coordinatedTargetSubstitution) validReady with
        | Error problem -> Assert.Contains("MIR063", problem)
        | Ok _ -> failwith "sealed authority admitted coordinated closure cleanup origin and target forgery"

        let substitutedKind =
            forgeBody (function
                | MirClosureStaticCleanup(field, typeId, target) ->
                    MirClosureDeferredThunk(target, [ field, Take, typeId ])
                | action -> action)

        match Pipeline.tryAdmitUnchecked builtins substitutedKind with
        | Error problem -> Assert.Contains("MIR079", problem)
        | Ok _ -> failwith "CodegenReady admitted a static-to-deferred closure cleanup substitution"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "BorrowCore")>]
    member _.``HIR rejects forged overlapping indexed Change operands``() =
        let bound =
            Helpers.bind
                "module Main; func Set(change left: i32, change right: i32) { left = right; } export func Main(): i32 { var values = [0, 42]; Set(change values[0], change values[1]); return values[0]; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = false

        let forge (value: HirExpression) =
            match value.Kind with
            | HirCall(target,
                      failureType,
                      failure,
                      [ ({ Kind = HirPass(_, Change, _, _, firstOperand) } as first)
                        ({ Kind = HirPass(index, Change, copy, cleanup, _) } as second) ]) ->
                changed <- true

                { value with
                    Kind =
                        HirCall(
                            target,
                            failureType,
                            failure,
                            [ first
                              { second with
                                  Kind = HirPass(index, Change, copy, cleanup, firstOperand) } ]
                        ) }
            | _ -> value

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirExpressionStatement(value, origin) ->
                                        HirExpressionStatement(forge value, origin)
                                    | statement -> statement) }) }

        Assert.True(changed, "the authentic two-argument Change call must be mutated")

        // HIR027 checks the argument rule on imported capsule bodies only (BORROW-OWNERS-002);
        // source HIR is left to MIR.
        let forgedCapsule =
            { forged with
                ImportedFunctionTemplateBodyIds = forged.Bodies |> List.map _.FunctionId |> Set.ofList }

        match Hir.verify builtins forgedCapsule with
        | Error message -> Assert.Contains("HIR027", message)
        | Ok _ -> failwith "forged indexed Change aliases crossed opaque HIR admission"

    [<Theory; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<InlineData("g2a-caller-callback-alias-overwritten")>]
    [<InlineData("g2a-caller-callback-index-independent")>]
    member _.``callback final stores preserve only reaching captured sources``(name: string) =
        let root = Helpers.repositoryRoot System.AppContext.BaseDirectory

        let source =
            System.IO.File.ReadAllText(
                System.IO.Path.Combine(root, "tests", "corpus", "run", "borrow-precision", name + ".buk")
            )

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let conflicts =
            Pipeline.semanticGenericRejectionsWithWork Production (MirWork.unmetered ignore ignore) generic

        Assert.True(conflicts.IsEmpty, sprintf "%A\ncontracts=%A" conflicts (Pipeline.contracts generic).Functions)

        generic
        |> MirText.instantiate
        |> Result.bind MirText.specialize
        |> Result.bind MirText.primitive
        |> Result.bind MirText.codegenReady
        |> Helpers.get
        |> ignore

    [<Theory; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<InlineData("scratch-change-overwrite-preallocated")>]
    [<InlineData("g2c-capture-view-store-field-valid")>]
    [<InlineData("callback-transitive-local-replacement")>]
    [<InlineData("w05-fixed-array-element-other-index-valid")>]
    [<InlineData("closure-copy-before-later-argument")>]
    [<InlineData("closure-copy-after-replacement")>]
    [<InlineData("callback-repeated-view-definition")>]
    member _.``final carrier replacements preserve exact loan lifetimes``(name: string) =
        let root = Helpers.repositoryRoot System.AppContext.BaseDirectory

        let source =
            System.IO.File.ReadAllText(
                System.IO.Path.Combine(root, "tests", "corpus", "run", "borrow-precision", name + ".buk")
            )

        let context = Helpers.semanticContext ()

        let source =
            source
                .Replace("import Std.Kernel.{Range};", "")
                .Replace(
                    "module Main;",
                    "module Main; union Option[T] { None, Some(T) } struct Range[T] { Start: T; End: T; }"
                )

        let bound = Helpers.bindKernelFixture context source |> Helpers.get
        let builtins = Helpers.builtins context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let conflicts =
            Pipeline.semanticGenericRejectionsWithWork Production (MirWork.unmetered ignore ignore) generic

        let result =
            generic
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady

        Assert.True(Result.isOk result && conflicts.IsEmpty, sprintf "%A\n%A" result conflicts)

        if name = "g2c-capture-view-store-field-valid" then
            let carry = bound.Module.Functions |> List.find (_.Name >> (=) "Carry")
            let target = { Root = ResultRoot; Path = [ "S" ] }
            let right = { Root = ParameterRoot 1; Path = [] }

            let expected =
                RelationDescriptor.create [ ExclusiveBorrow(target, [ right ]); BackedBy(target, [ right ]) ]
                |> Helpers.get

            Assert.Equal(expected, (Pipeline.contracts generic).Functions[carry.FunctionId].Relations)

    [<Theory; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    [<InlineData("closure-copy-before-later-argument", "if Head(current)", "a[0] = 7; if Head(current)")>]
    [<InlineData("callback-repeated-view-definition", "if Head(chosen)", "a[0] = 7; if Head(chosen)")>]
    member _.``captured copies keep their actual construction referent``(name: string, before: string, after: string) =
        let root = Helpers.repositoryRoot System.AppContext.BaseDirectory

        let source =
            System.IO.File.ReadAllText(
                System.IO.Path.Combine(root, "tests", "corpus", "run", "borrow-precision", name + ".buk")
            )

        let source =
            source
                .Replace(before, after)
                .Replace("import Std.Kernel.{Range};", "")
                .Replace("module Main;", "module Main; struct Range[T] { Start: T; End: T; }")

        let context = Helpers.semanticContext ()
        let bound = Helpers.bindKernelFixture context source |> Helpers.get
        let builtins = Helpers.builtins context

        let generic =
            bound
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        // The head of the build's SemanticGeneric rejections is this boundary borrow conflict
        // (a source violation with a borrow witness), not any other rejection.
        match Pipeline.semanticGenericRejectionsWithWork Production (MirWork.unmetered ignore ignore) generic with
        | SourceViolation violation :: _ -> Assert.NotEmpty violation.Borrows
        | other -> failwithf "expected a boundary borrow conflict first, got %A" other

    // BORROW-CLOSEOUT-002 C6 review F4: a hands-back carrier (here the aggregate `h` holding the
    // fallible Take owner `r`) still available at a failure exit is the owner escaping it (MIR057),
    // as the Take parameter itself is, independently of the binder's and HIR's walks. The forge drops
    // the consuming call on the failing branch, so `h` alone reaches `fail` while `r` is retired. At
    // SemanticGeneric (the Production verification phase) no MustDrop-local or storage exit check runs,
    // so without the carrier rule MIR admits it.
    [<Fact; Trait("Category", "MIR"); Trait("Category", "BorrowCore")>]
    member _.``a carrier of a fallible Take owner escaping a failure exit is MIR057``() =
        let source =
            "module Main; enum A { X } @must_drop struct Res { Id: i32; @cleanup func Close(take self) [noalloc, no_panic, no_trap] { return; } } struct Holder { R: Res; } func Consume(take h: Holder) [noalloc, no_panic, no_trap] { return; } func Use(v: i32, take r: Res): i32 fails A { let h = Holder { R: take r }; if v == 1 { Consume(take h); fail A.X; } Consume(take h); return v; } export func Main(): i32 { return Use(2, Res { Id: 1 }) catch { _ => 42, }; }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound
        let useBody = hir.Bodies |> List.find (fun body -> body.Name = "Use")
        let consume = hir.Bodies |> List.find (fun body -> body.Name = "Consume")
        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable changed = 0

        let consumes =
            function
            | MirEvaluate { Kind = MirCall(target, _) } -> target = consume.FunctionId
            | _ -> false

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun program ->
                    { program with
                        Functions =
                            program.Functions
                            |> List.map (fun body ->
                                if body.FunctionId <> useBody.FunctionId then
                                    body
                                else
                                    let failing =
                                        body.Blocks
                                        |> List.filter (fun block ->
                                            match block.Terminator with
                                            | Some(MirFail _) -> true
                                            | _ -> false)
                                        |> List.map _.Id
                                        |> Set.ofList

                                    let blocks =
                                        body.Blocks
                                        |> List.map (fun block ->
                                            match block.Terminator with
                                            | Some(MirInvokeNoPanic(target, _, success)) when
                                                target = consume.FunctionId && failing.Contains success
                                                ->
                                                changed <- changed + 1

                                                { block with
                                                    Terminator = Some(MirGoto success) }
                                            | _ when
                                                failing.Contains block.Id && List.exists consumes block.Instructions
                                                ->
                                                changed <- changed + 1

                                                { block with
                                                    Instructions =
                                                        block.Instructions |> List.filter (consumes >> not) }
                                            | _ -> block)

                                    { body with Blocks = blocks }) })
                generic

        Assert.Equal(1, changed)

        match result with
        | Error problem -> Assert.Contains("MIR057 fallible Take owner escapes failure", problem)
        | Ok _ -> failwith "MIR admitted a carrier of a fallible Take owner escaping a failure exit"
