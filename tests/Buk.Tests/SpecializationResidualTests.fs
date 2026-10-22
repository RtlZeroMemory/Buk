// What this file is:
// Specialization parity tests for PERF-REDUNDANT-001 T1.6 (residual-only second interface
// resolution). `SpecializationResidualTests` is one xUnit collection of the MIR domain.
// What it does:
// For pinned corpus `run/` cases, compares the Specialized body's StructuralFingerprint with the
// golden captured at the parent commit (tests/fixtures/perf-parity/t1-6.json), and runs the
// former full second resolution (instantiation's resolution over every function, then panic
// settling) beside the residual pass on the case's Instantiated body: their functions,
// selections and constant failures must be equal, and the full run must return every function
// without an interface site unchanged (idempotence). A census keeps the pinned cases honest:
// every one holds an interface site, and some change a terminator or select Discharge. A forged
// interface invoke on a pinned body covers the branch no corpus input reaches: a residual
// dispatch after which settling drops a Panic edge.
// Why and how:
// Specialization rewrites only the functions that still hold an interface site. That is exact
// only because instantiation's output is a fixed point of its own rewrite away from those
// sites; these tests check that claim on inputs that do have sites (ruling R12).
namespace Buk.Tests

open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

// SpecializationResidual owns one pinned case's Specialized fingerprint and its two resolutions.
module internal SpecializationResidual =
    let golden () = PrimitiveParity.golden "t1-6"

    let private messages (diagnostics: ResizeArray<Diagnostic>) =
        diagnostics
        |> Seq.map (fun problem -> $"{problem.Id} {problem.Message}")
        |> Seq.toList

    /// One case, one session: the Specialized fingerprint, the Instantiated functions, and the
    /// full and residual resolutions of the Instantiated body with their constant failures.
    type Observation =
        { Fingerprint: string
          Functions: MirFunction list
          Discharge: InterfaceId option
          Full: Result<MirFunction list * MirSpecializationSelection list, string> * string list
          Residual: Result<MirFunction list * MirSpecializationSelection list, string> * string list }

    /// The package's builtins (the semantic context the MIR was lowered from) and the raw
    /// Instantiated body, captured through the identity forge.
    let instantiated (session: CompilerSession) =
        let captured = ref None

        Pipeline.tryAdmitInstantiatedUnchecked
            (fun body ->
                captured.Value <- Some body
                body)
            (session.InstantiatedMir() |> Helpers.get)
        |> Helpers.get

        SemanticContext.builtins (session.Bind() |> Helpers.get).Module.Context, captured.Value.Value

    let observe path =
        PrimitiveParity.caseSession "residual" path (fun session ->
            let fingerprint =
                session.SpecializedMir()
                |> Helpers.get
                |> Pipeline.fingerprint
                |> ContentHash.value

            let builtins, body = instantiated session
            let fullFailures = ResizeArray<Diagnostic>()
            let residualFailures = ResizeArray<Diagnostic>()
            let full = MirTransforms.resolveInterfaceCalls ignore builtins fullFailures body

            let residual =
                MirTransforms.resolveResidualInterfaceSites ignore builtins residualFailures body

            { Fingerprint = fingerprint
              Functions = body.Functions
              Discharge = Map.tryFind DischargeProtocol body.AuthenticatedProtocols
              Full = full, messages fullFailures
              Residual = residual, messages residualFailures })

    /// Whether the residual pass selected a Discharge conformance.
    let dischargeSelected (observation: Observation) =
        match observation.Discharge, fst observation.Residual with
        | Some discharge, Ok(_, selections) -> selections |> List.exists (_.InterfaceId >> (=) discharge)
        | _ -> false

    /// Whether any function of the full resolution has a terminator other than its input's.
    let terminatorChanged (observation: Observation) =
        match fst observation.Full with
        | Ok(functions, _) ->
            List.zip observation.Functions functions
            |> List.exists (fun (before, after) ->
                before.Blocks.Length <> after.Blocks.Length
                || List.exists2
                    (fun (left: MirBlock) (right: MirBlock) -> left.Terminator <> right.Terminator)
                    before.Blocks
                    after.Blocks)
        | Error _ -> false

    // The interface sites of a block (slot calls and method addresses, at any depth) as the
    // operands of an interface invoke.
    let private interfaceSites (block: MirBlock) =
        let rec sites (value: MirValue) =
            (match value.Kind with
             | MirInterfaceCall(subject, interfaceId, slot, arguments, interfaceArguments) ->
                 [ subject, interfaceId, slot, arguments, interfaceArguments ]
             | MirInterfaceMethodAddress(subject, interfaceId, slot, interfaceArguments) ->
                 [ subject, interfaceId, slot, [], interfaceArguments ]
             | _ -> [])
            @ (MirValue.children value |> List.collect sites)

        (block.Instructions |> List.collect MirInstruction.values)
        @ (block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [])
        |> List.collect sites

    /// Forged Instantiated bodies (for the transforms only, never admitted) in which a block's
    /// first interface site also ends the block as a panicking interface invoke, whose success block
    /// carries the old terminator and whose panic block panics. When specialization dispatches
    /// it to a target that does not reach Panic, settling drops the edge and prunes the block.
    let settlingForgeries (body: UncheckedMir) =
        seq {
            for function' in body.Functions do
                for block in function'.Blocks do
                    for site in interfaceSites block |> List.truncate 1 do
                        match site, block.Terminator with
                        | (subject, interfaceId, slot, arguments, interfaceArguments), Some terminator ->
                            let next = (function'.Blocks |> List.map (_.Id >> BlockId.value) |> List.max) + 1

                            let success = BlockId.create next
                            let panic = BlockId.create (next + 1)

                            let invoke =
                                MirInterfaceInvokePanic(
                                    subject,
                                    interfaceId,
                                    slot,
                                    arguments,
                                    success,
                                    panic,
                                    interfaceArguments
                                )

                            let blocks =
                                (function'.Blocks
                                 |> List.map (fun candidate ->
                                     if candidate.Id = block.Id then
                                         { candidate with
                                             Terminator = Some invoke }
                                     else
                                         candidate))
                                @ [ { Id = success
                                      Instructions = []
                                      Terminator = Some terminator }
                                    { Id = panic
                                      Instructions = []
                                      Terminator = Some MirPanic } ]

                            let functions =
                                body.Functions
                                |> List.map (fun candidate ->
                                    if candidate.FunctionId = function'.FunctionId then
                                        { candidate with Blocks = blocks }
                                    else
                                        candidate)

                            yield function'.FunctionId, block.Id, panic, { body with Functions = functions }
                        | _ -> ()
        }

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type SpecializationResidualTests() =
    static member Cases: obj array seq =
        SpecializationResidual.golden ()
        |> Map.toSeq
        |> Seq.map (fun (path, _) -> [| box path |])

    [<Theory; MemberData(nameof SpecializationResidualTests.Cases)>]
    member _.``a pinned case's Specialized MIR equals its golden and the residual pass equals the full second resolution``
        (path: string)
        =
        let observation = SpecializationResidual.observe path
        ParityRender.recapture "t1-6" path observation.Fingerprint
        Assert.Equal(SpecializationResidual.golden () |> Map.find path, observation.Fingerprint)
        Assert.Equal(observation.Full, observation.Residual)

        // Idempotence: away from interface sites the full run returns its input unchanged.
        match fst observation.Full with
        | Ok(functions, _) ->
            Assert.Equal(observation.Functions.Length, functions.Length)

            for before, after in List.zip observation.Functions functions do
                if not (MirTransforms.functionHoldsResidualSite ignore before) then
                    Assert.Equal(before, after)
        | Error problem -> failwithf "%s: second resolution failed: %s" path problem

    [<Fact>]
    member _.``every pinned case holds interface sites, some change a terminator and some select Discharge``() =
        let census =
            SpecializationResidual.golden ()
            |> Map.toList
            |> List.map (fun (path, _) ->
                let observation = SpecializationResidual.observe path

                path,
                observation.Functions
                |> List.exists (MirTransforms.functionHoldsResidualSite ignore),
                SpecializationResidual.terminatorChanged observation,
                SpecializationResidual.dischargeSelected observation)

        let count predicate =
            census |> List.filter predicate |> List.length

        // At the parent capture: 50 of 50 hold a site, 22 change a terminator.
        Assert.True(count (fun (_, sites, _, _) -> sites) = census.Length, $"%A{census}")
        Assert.True(count (fun (_, _, changed, _) -> changed) >= 20, $"%A{census}")
        Assert.True(count (fun (_, _, _, discharge) -> discharge) >= 1, $"%A{census}")

    // No corpus input makes the residual rewrite change a terminator in a way settling then
    // changes (instantiation already dispatched every invoke whose target is executable; a
    // mutant that never settles passes all 2180 run/ cases). This forged site covers that branch:
    // the residual pass must settle exactly as the full second resolution does.
    [<Fact>]
    member _.``a residual dispatch to a non-panicking target settles like the full second resolution``() =
        let settled =
            SpecializationResidual.golden ()
            |> Map.toSeq
            |> Seq.collect (fun (path, _) ->
                PrimitiveParity.caseSession "residual-forged" path (fun session ->
                    let builtins, body = SpecializationResidual.instantiated session

                    SpecializationResidual.settlingForgeries body
                    |> Seq.choose (fun (functionId, blockId, panic, forged) ->
                        match MirTransforms.resolveInterfaceCalls ignore builtins (ResizeArray()) forged with
                        | Ok(functions, _) ->
                            let function' = functions |> List.find (_.FunctionId >> (=) functionId)

                            let dropped =
                                function'.Blocks
                                |> List.exists (fun block ->
                                    block.Id = blockId
                                    && (match block.Terminator with
                                        | Some(MirInvokeNoPanic _) -> true
                                        | _ -> false))

                            if dropped && not (function'.Blocks |> List.exists (_.Id >> (=) panic)) then
                                Some(builtins, forged)
                            else
                                None
                        | Error _ -> None)
                    |> Seq.tryHead
                    |> Option.toList))
            |> Seq.tryHead

        match settled with
        | None -> failwith "no pinned case yields a forged interface invoke that settling changes"
        | Some(builtins, forged) ->
            let full =
                MirTransforms.resolveInterfaceCalls ignore builtins (ResizeArray()) forged

            let residual =
                MirTransforms.resolveResidualInterfaceSites ignore builtins (ResizeArray()) forged

            Assert.Equal(full, residual)
